using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.App;

internal static class PerfLog
{
    public const string Variable = "PLAYERPLUS_PERF_LOG";
    public const string MpvVariable = "PLAYERPLUS_MPV_LOG";

    private static readonly string? Path = Environment.GetEnvironmentVariable(Variable);
    private static readonly Lock Gate = new();

    public static void Received(OpenRequest request)
    {
        if (Path == null || request.ClientStartedAt == 0) return;
        Write($"received\tclient_to_server_ms={SinceClient(request.ClientStartedAt):F1}\tfiles={request.Files.Count}{Step("main", request.ClientEnteredAt)}{Step("pipe", request.ClientConnectedAt)}");

        // from the client's start; what is left up to client_to_server_ms is the write and the read
        string Step(string name, long at) =>
            at == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"\tclient_{name}_ms={(at - request.ClientStartedAt) / 10_000.0:F1}");
    }

    public static void Shown(OpenRequest request)
    {
        if (Path == null || request.ClientStartedAt == 0) return;
        AfterFrame(() => Write($"shown\tclient_to_visible_ms={SinceClient(request.ClientStartedAt):F1}"));
    }

    // the first photo picture after an open request: the preview or the frame
    public static void PhotoShown(long clientStartedAt, bool preview)
    {
        if (Path == null || clientStartedAt == 0) return;
        AfterFrame(() => Write($"photo_{(preview ? "preview" : "frame")}\tclient_to_visible_ms={SinceClient(clientStartedAt):F1}"));
    }

    public static void Decoded(string file, int width, int height, int shownWidth, int shownHeight, double openMs, double previewMs, double frameMs)
    {
        if (Path == null) return;
        Write($"decode\tfile={System.IO.Path.GetFileName(file)}\tsize={width}x{height}\tdecoded={shownWidth}x{shownHeight}\topen_ms={openMs:F1}\tpreview_ms={previewMs:F1}\tframe_ms={frameMs:F1}");
    }

    public static void Prefetched(string file, double ms)
    {
        if (Path == null) return;
        Write($"prefetch\tfile={System.IO.Path.GetFileName(file)}\tms={ms:F1}");
    }

    public static void PictureCopied(string file, int width, int height, bool png, double ms)
    {
        if (Path == null) return;
        Write($"picture_copied\tfile={System.IO.Path.GetFileName(file)}\tsize={width}x{height}\tpng={png}\tms={ms:F1}");
    }

    public static void MediaEngine(double ms, bool libraryLoaded)
    {
        if (Path == null) return;
        Write($"media_engine\tcreate_ms={ms:F1}\tlibrary_was_loaded={libraryLoaded}");
    }

    // the queued song took over inside mpv, no new load
    public static void SongAdvanced(string file)
    {
        if (Path == null) return;
        Write($"song_advanced\tfile={System.IO.Path.GetFileName(file)}");
    }

    // from loadfile to the first played frame, and from the client when the file came with the request
    public static void MediaPlaying(string file, double ms, double duration, long clientStartedAt)
    {
        if (Path == null) return;
        var client = clientStartedAt != 0 ? $"\tclient_to_playing_ms={SinceClient(clientStartedAt):F1}" : "";
        Write($"media_playing\tfile={System.IO.Path.GetFileName(file)}\tload_ms={ms:F1}\tduration={duration:F1}{client}");
    }

    public static bool Enabled => Path != null;

    // from the start of the read to the first rows on screen, and to the whole list
    public static void WatchFolder(FolderModel model)
    {
        if (Path == null) return;
        var started = Stopwatch.GetTimestamp();
        var first = false;
        EventHandler? onChanged = null;
        onChanged = (_, _) =>
        {
            if (!first && model.AllItems.Count > 0)
            {
                first = true;
                var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                AfterFrame(() => Write($"folder_rows\tfirst_rows_ms={ms:F1}\tto_frame_ms={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1}"));
            }
            if (!model.IsLoaded) return;
            model.Changed -= onChanged;
            Write($"folder_loaded\tms={Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1}\tfiles={model.AllItems.Count}");
        };
        model.Changed += onChanged;
    }

    // from the key to the first frame at the new size
    public static void Fullscreen(long startedAt, bool entered, Func<string?> video)
    {
        if (Path == null) return;
        AfterFrame(() =>
        {
            var ms = Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            Write($"fullscreen\t{(entered ? "enter" : "leave")}_ms={ms:F1}{(video() is { } frames ? "\t" + frames : "")}");
        });
    }

    public static void RotationSaved(string file, double ms, long grew)
    {
        if (Path == null) return;
        Write($"rotation_saved\tfile={System.IO.Path.GetFileName(file)}\tms={ms:F1}\tgrew_bytes={grew}");
    }

    // how far the photo point under the cursor moved during a wheel zoom, in screen pixels
    public static void Anchored(double drift, double zoom)
    {
        if (Path == null) return;
        Write($"zoom_anchor\tzoom={zoom * 100:F0}\tdrift_px={drift:F2}");
    }

    public static void FullDecoded(string file, int width, int height, double ms)
    {
        if (Path == null) return;
        Write($"full\tfile={System.IO.Path.GetFileName(file)}\tsize={width}x{height}\tms={ms:F1}");
    }

    // frame intervals of one zoom or pan animation
    public static void Animated(IReadOnlyList<double> frames, double zoom)
    {
        if (Path == null || frames.Count == 0) return;
        var sorted = frames.Order().ToList();
        var p95 = sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1];
        Write($"zoom_anim\tzoom={zoom * 100:F0}\tframes={frames.Count}\tavg_ms={frames.Average():F1}\tp95_ms={p95:F1}\tmax_ms={sorted[^1]:F1}");
    }

    // from the step in the folder to the full frame on screen
    public static void Switched(long startedAt, bool cached)
    {
        if (Path == null) return;
        AfterFrame(() => Write($"photo_switch\tms={Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds:F1}\tcached={cached}"));
    }

    // the picture is on screen once the second Rendering tick fires
    private static void AfterFrame(Action log)
    {
        var ticks = 0;
        EventHandler? onRendering = null;
        onRendering = (_, _) =>
        {
            if (++ticks < 2) return;
            CompositionTarget.Rendering -= onRendering;
            log();
        };
        CompositionTarget.Rendering += onRendering;
    }

    private static double SinceClient(long clientStartedAt) =>
        (DateTime.UtcNow.ToFileTimeUtc() - clientStartedAt) / 10_000.0;

    private static void Write(FormattableString line)
    {
        lock (Gate)
        {
            try
            {
                File.AppendAllText(Path!, line.ToString(CultureInfo.InvariantCulture) + $"\tat={DateTime.Now:yyyy-MM-ddTHH:mm:ss.fff}" + Environment.NewLine);
            }
            catch (IOException)
            {
            }
        }
    }
}
