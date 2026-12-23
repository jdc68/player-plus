using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PlayerPlus.Imaging;
using PlayerPlus.Interop;
using PlayerPlus.Core;
using PlayerPlus.Core.Playback;
using PlayerPlus.Media;

namespace PlayerPlus.App.Views;

public sealed class MediaView : UserControl
{
    private static readonly TimeSpan ReleaseWait = TimeSpan.FromSeconds(2);
    private const string PhotoBackground = "#0D0D0D";
    public const double MaxVolume = 200;
    private const long DefaultSubtitleMargin = 22;

    // far below hearing; a change of filters would break the picture's clock
    private const double SilentGain = -150;

    private MpvPlayer? player;
    private SideSound? side;
    private FramePreview? preview;
    private long started;
    private bool restarted;
    private double volume = 100;
    private double speed = 1;
    private double? startAt;
    private bool audioOnly;
    private bool loopFile;
    private string? queued;
    private string? defaultAudioDisplay;
    private bool prewarmed;

    public MediaView()
    {
        Background = Brushes.Black;
        Content = Surface;
        // on a cold start the file comes before the window is on screen
        Surface.Built += () => Dispatcher.BeginInvoke(() =>
        {
            if (Path != null && player == null) Play(Path, IsAnimation, startAt, audioOnly, loopFile);
            else if (prewarmed && MpvLibrary.IsLoaded) Player();
        });
    }

    public VideoSurface Surface { get; } = new();

    // the file mpv was asked for last; null once stopped
    public string? Path { get; private set; }

    public bool IsAnimation { get; private set; }

    // read when asked: a per-frame event would wake the UI 60 times a second
    public double Position => Path != null && player?.GetDouble("time-pos") is { } t ? t : 0;

    public double Duration { get; private set; }

    public bool Paused { get; private set; }

    public bool AtEnd { get; private set; }

    public double Volume => volume;

    // the chosen speed holds for the next videos; songs, animations and any sound always play at 1×
    public double Speed => speed;

    public bool Muted { get; private set; }

    public IReadOnlyList<MediaChapter> Chapters { get; private set; } = [];

    public IReadOnlyList<MediaTrack> Tracks { get; private set; } = [];

    public MediaTrack? Subtitle => Tracks.FirstOrDefault(t => t.Kind == TrackKind.Subtitle && t.Selected);

    public MediaTrack? Audio => Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && t.Selected);

    public double SubtitleDelay { get; private set; }

    public double SubtitleScale { get; private set; } = 1;

    // null is the file's own shape
    public string? Aspect { get; private set; }

    public int Rotation { get; private set; }

    public double? LoopFrom { get; private set; }

    public double? LoopTo { get; private set; }

    // after a file loads: its tracks are known, the caller picks subtitles and audio
    public event Action? TracksLoaded;

    // a song's tags and format, once it plays
    public AudioTags? Tags { get; private set; }

    public event Action? TagsRead;

    // the queued next song took over without a gap
    public event Action<string>? Advanced;

    // the shown size is known or changed: a new file, aspect or filter
    public event Action? FrameSized;

    public (double Width, double Height) PixelSize
    {
        get
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            return (ActualWidth * dpi.DpiScaleX, ActualHeight * dpi.DpiScaleY);
        }
    }

    // a small frame for the seek bar
    public event Action<MpvImage>? PreviewReady;

    public event Action<string, string>? Failed;
    public event Action<string, double, double>? Playing;
    // pause, volume, duration or chapters moved
    public event Action? Changed;
    // a video or song is left: path, position and duration, for the place to come back to
    public event Action<string, double, double>? Leaving;
    // a video or song played to its end, not an animation
    public event Action? Ended;

    // left its end again: played from the start or seeked back
    public event Action? Resumed;

    // an animated photo loops, is never stretched above 100% and sits on the photo background
    // a song shows no picture, mpv doesn't decode its cover
    public void Play(string path, bool animation = false, double? start = null, bool audio = false, bool loop = false)
    {
        Leave();
        preview?.Stop();
        Path = path;
        startAt = start;
        IsAnimation = animation;
        audioOnly = audio;
        loopFile = loop;
        queued = null;
        Tags = null;
        Aspect = null;
        Rotation = 0;
        LoopFrom = LoopTo = null;
        ClearState();
        started = Stopwatch.GetTimestamp();
        restarted = false;
        if (Player() is not { } mpv) return;
        try
        {
            mpv.Set("loop-file", animation || loop ? "inf" : "no");
            defaultAudioDisplay ??= mpv.GetString("audio-display") ?? "embedded-first";
            mpv.Set("audio-display", audio ? "no" : defaultAudioDisplay);
            side?.Stop();
            mpv.Set("speed", animation || audio ? 1.0 : speed);
            mpv.Set("volume-gain", SoundAside ? SilentGain : 0.0);
            mpv.Set("start", start is { } at ? Invariant(at) : "none");
            // subtitles start off for every file, the app turns them on after the load
            mpv.Set("sid", "no");
            mpv.Set("aid", "auto");
            mpv.Set("video-unscaled", animation ? "downscale-big" : "no");
            mpv.Set("background-color", animation ? PhotoBackground : "#000000");
            mpv.Set("video-zoom", 0.0);
            mpv.Set("video-pan-x", 0.0);
            mpv.Set("video-pan-y", 0.0);
            mpv.Set("ab-loop-a", "no");
            mpv.Set("ab-loop-b", "no");
            mpv.Set("video-aspect-override", "-1");
            mpv.Set("video-rotate", 0L);
            mpv.Load(path);
            // unpause after load so the new file starts playing immediately
            mpv.Set("pause", false);
        }
        catch (MpvException e)
        {
            Failed?.Invoke(path, e.Message);
        }
    }

    public void Stop() => Stop(wait: false);

    // repeat one: the song plays again at its end
    public void SetLoop(bool loop)
    {
        loopFile = loop;
        if (!IsAnimation) Try(p => p.Set("loop-file", loop ? "inf" : "no"));
    }

    // the next song waits in mpv's playlist, so the sound runs on without a gap
    public void Queue(string? next)
    {
        if (Path == null || IsAnimation || string.Equals(next, queued, StringComparison.OrdinalIgnoreCase)) return;
        queued = next;
        Try(p =>
        {
            p.Command("playlist-clear");
            if (next != null) p.Command("loadfile", next, "append");
        });
    }

    // the file is free for delete or rename once this returns
    public void Release() => Stop(wait: true);

    // the pause state after the toggle; at the end it plays again from the start
    public bool TogglePause()
    {
        Try(p =>
        {
            if (AtEnd && !IsAnimation)
            {
                p.Command("seek", "0", "absolute+exact");
                p.Set("pause", false);
            }
            else
            {
                p.Command("cycle", "pause");
            }
        });
        return player?.GetFlag("pause") == true;
    }

    // keyframes are quick enough to follow a dragged thumb, the drop lands exactly
    public void Seek(double seconds, bool exact = true) =>
        Try(p => p.Command("seek", Invariant(Math.Max(0, seconds)), exact ? "absolute+exact" : "absolute+keyframes"));

    public void Preview(double seconds)
    {
        if (Path is not { } path || IsAnimation || audioOnly) return;
        preview ??= new FramePreview(SynchronizationContext.Current, (from, frame) =>
        {
            if (from == Path) PreviewReady?.Invoke(frame);
        });
        preview.Show(path, seconds);
    }

    public void SeekBy(double seconds) => Try(p => p.Command("seek", Invariant(seconds), "relative+exact"));

    public void SetVolume(double value)
    {
        volume = Math.Clamp(Math.Round(value), 0, MaxVolume);
        Try(p =>
        {
            p.Set("volume", volume);
            p.Set("mute", false);
        });
        Changed?.Invoke();
    }

    public void ToggleMute() => Try(p => p.Set("mute", !Muted));

    public void SetSpeed(double value)
    {
        speed = value;
        if (!IsAnimation && !audioOnly) Try(p => p.Set("speed", value));
        FollowSound(moved: false);
        Changed?.Invoke();
    }

    private bool SoundAside => Path != null && !IsAnimation && !audioOnly && Math.Abs(speed - 1) > 0.001;

    // moved: the picture jumped or a new file is on, the sound goes to the same place
    private void FollowSound(bool moved)
    {
        Try(p =>
        {
            p.Set("volume-gain", SoundAside ? SilentGain : 0.0);
            var track = p.GetString("aid");
            if (!SoundAside || Path is not { } path || track is null or "no" or "auto")
            {
                side?.Stop();
                return;
            }
            // still loading: the restart that follows comes here again
            if (p.GetDouble("time-pos") is not { } at) return;
            side ??= new SideSound(SynchronizationContext.Current, new KeyValuePair<string, string>("log-file", SideLog));
            if (side.Path != path)
            {
                side.Play(path, at, track, volume, Muted, Paused);
                return;
            }
            side.SelectTrack(track);
            if (moved) side.Seek(at);
            side.Pause(Paused);
        });
    }

    private static string SideLog => Environment.GetEnvironmentVariable(PerfLog.MpvVariable) is { Length: > 0 } file ? file + ".sound" : "";

    // the photo view's zoom and pan, which the hidden first frame keeps, drawn by mpv
    public void ShowView(Viewport view)
    {
        if (view.ImageWidth <= 0 || view.ImageHeight <= 0 || view.FitScale <= 0) return;
        double w = view.ImageWidth * view.Scale, h = view.ImageHeight * view.Scale;
        var zoom = Math.Log2(view.Scale / view.FitScale);
        var panX = (view.X + w / 2 - view.ViewWidth / 2) / w;
        var panY = (view.Y + h / 2 - view.ViewHeight / 2) / h;
        Try(p =>
        {
            p.Set("video-zoom", zoom);
            p.Set("video-pan-x", panX);
            p.Set("video-pan-y", panY);
        });
    }

    // perf log only: frames mpv dropped or showed late so far in this file
    public string? FrameCounts()
    {
        string? counts = null;
        if (Path != null && !IsAnimation)
            Try(p => counts = $"dropped={p.GetLong("frame-drop-count") ?? 0}\tdecoder_dropped={p.GetLong("decoder-frame-drop-count") ?? 0}\tdelayed={p.GetLong("vo-delayed-frame-count") ?? 0}");
        return counts;
    }

    public void ShowVideoView(VideoView view)
    {
        if (!view.IsValid) return;
        var (zoom, panX, panY) = view.ToMpv();
        Try(p =>
        {
            p.Set("video-zoom", zoom);
            p.Set("video-pan-x", panX);
            p.Set("video-pan-y", panY);
        });
    }

    public void SelectTrack(TrackKind kind, long? id)
    {
        var name = kind == TrackKind.Audio ? "aid" : "sid";
        Try(p => p.Set(name, id is { } n ? n.ToString(CultureInfo.InvariantCulture) : "no"));
    }

    // mpv steps through start set, end set and off
    public (double? From, double? To) ToggleLoop()
    {
        double? from = null, to = null;
        Try(p =>
        {
            p.Command("ab-loop");
            from = LoopPoint(p.GetString("ab-loop-a"));
            to = LoopPoint(p.GetString("ab-loop-b"));
        });
        (LoopFrom, LoopTo) = (from, to);
        return (from, to);
    }

    public void ClearLoop()
    {
        LoopFrom = LoopTo = null;
        Try(p =>
        {
            p.Set("ab-loop-a", "no");
            p.Set("ab-loop-b", "no");
        });
    }

    private static double? LoopPoint(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : null;

    public void SetAspect(string? aspect)
    {
        Aspect = aspect;
        Try(p => p.Set("video-aspect-override", aspect ?? "-1"));
    }

    public void Rotate()
    {
        Rotation = VideoShape.NextRotation(Rotation);
        Try(p => p.Set("video-rotate", (long)Rotation));
    }

    // the picture as shown, after aspect and rotation
    public (long Width, long Height)? ShownSize()
    {
        long? width = null, height = null;
        long turn = Rotation;
        Try(p =>
        {
            width = p.GetLong("dwidth");
            height = p.GetLong("dheight");
            // a phone video says how it was held, dwidth leaves that out
            turn += p.GetLong("current-tracks/video/demux-rotation") ?? 0;
        });
        if (width is not > 0 || height is not > 0) return null;
        return turn % 180 == 0 ? (width.Value, height.Value) : (height.Value, width.Value);
    }

    // the frame as on screen, subtitles too; off the UI thread, a 4K PNG takes a while
    public Task<bool> SaveFrame(string file)
    {
        if (player is not { } p || Path == null || IsAnimation) return Task.FromResult(false);
        return Task.Run(() =>
        {
            try
            {
                p.Command("screenshot-to-file", file, "subtitles");
                return System.IO.File.Exists(file);
            }
            catch (Exception e) when (e is MpvException or ObjectDisposedException)
            {
                return false;
            }
        });
    }

    private long subtitleMargin = DefaultSubtitleMargin;

    // part of the window height kept free under the subtitles
    public void LiftSubtitles(double part)
    {
        // mpv counts the margin on a 720-line window
        var margin = DefaultSubtitleMargin + (long)Math.Round(Math.Clamp(part, 0, 0.5) * 720);
        if (margin == subtitleMargin) return;
        subtitleMargin = margin;
        Try(p => p.Set("sub-margin-y", margin));
    }

    private string? audioLanguage;

    // mpv picks the audio by language on its own, from the next file on
    public void PreferAudio(string? language)
    {
        audioLanguage = language;
        Try(p => p.Set("alang", language ?? ""));
    }

    public void AddSubtitle(string path) => Try(p => p.Command("sub-add", path, "select"));

    // the new value is known at once, for the menu that stays open
    public void ShiftSubtitles(double seconds)
    {
        SubtitleDelay = Math.Round(SubtitleDelay + seconds, 1);
        Try(p => p.Set("sub-delay", SubtitleDelay));
    }

    public void ScaleSubtitles(double factor)
    {
        SubtitleScale = Math.Clamp(Math.Round(SubtitleScale * factor, 2), 0.5, 3);
        Try(p => p.Set("sub-scale", SubtitleScale));
    }

    public void ResetSubtitles()
    {
        SubtitleDelay = 0;
        SubtitleScale = 1;
        Try(p =>
        {
            p.Set("sub-delay", 0.0);
            p.Set("sub-scale", 1.0);
        });
    }

    public void FrameStep(bool forward) => Try(p => p.Command(forward ? "frame-step" : "frame-back-step"));

    // loads libmpv off the UI thread and starts the engine, so the first video only loads its file
    public void Warm()
    {
        if (player != null) return;
        // the video window may not be built yet; then Built makes the engine
        prewarmed = true;
        Task.Run(() => MpvLibrary.TryLoad(out _)).ContinueWith(t =>
        {
            if (t.Result) Dispatcher.BeginInvoke(() => Player());
        }, TaskScheduler.Default);
    }

    public void Shutdown()
    {
        side?.Dispose();
        side = null;
        preview?.Dispose();
        preview = null;
        player?.Dispose();
        player = null;
    }

    private void Leave()
    {
        if (Path == null || IsAnimation || Duration <= 0) return;
        Leaving?.Invoke(Path, Position, Duration);
    }

    private void Stop(bool wait)
    {
        Leave();
        Path = null;
        IsAnimation = false;
        queued = null;
        Tags = null;
        ClearState();
        preview?.Stop(wait ? ReleaseWait : null);
        Try(p =>
        {
            side?.Stop(wait ? ReleaseWait : null);
            if (wait) p.StopAndWait(ReleaseWait);
            else p.Command("stop");
        });
    }

    private void Try(Action<MpvPlayer> action)
    {
        if (player == null) return;
        try
        {
            action(player);
        }
        catch (MpvException)
        {
        }
    }

    private MpvPlayer? Player()
    {
        if (player != null) return player;
        var wid = Surface.Handle;
        // without a window of ours mpv would open its own
        if (wid == 0) return null;
        var clock = Stopwatch.GetTimestamp();
        var warm = MpvLibrary.IsLoaded;
        var shaders = System.IO.Path.Combine(AppPaths.CacheFolder, "shaders");
        try
        {
            // mpv writes no cache into a folder that isn't there
            System.IO.Directory.CreateDirectory(shaders);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
        }
        try
        {
            player = new MpvPlayer(
            [
                new("wid", wid.ToString(CultureInfo.InvariantCulture)),
                new("vo", "gpu-next"),
                new("gpu-api", "d3d11"),
                new("hwdec", "auto-safe"),
                new("idle", "yes"),
                // the video output outlives a stop: building it again costs ~250 ms of black window on the next video
                new("force-window", "yes"),
                new("keep-open", "yes"),
                new("volume-max", Invariant(MaxVolume)),
                new("volume", Invariant(volume)),
                new("volume-gain-min", Invariant(SilentGain)),
                new("replaygain", "track"),
                new("gapless-audio", "weak"),
                new("prefetch-playlist", "yes"),
                // see-through pixels as in the photo view
                new("background", "tiles"),
                new("background-tile-color-0", "#1C1C1C"),
                new("background-tile-color-1", "#2A2A2A"),
                new("background-tile-size", "8"),
                new("osc", "no"),
                new("load-scripts", "no"),
                new("ytdl", "no"),
                // input goes to the overlay, mpv only draws
                new("input-default-bindings", "no"),
                new("input-vo-keyboard", "no"),
                new("input-cursor", "no"),
                new("cursor-autohide", "no"),
                // a file.srt next to file.mkv, or file.en.srt, comes in by itself
                new("sub-auto", "fuzzy"),
                new("sid", "no"),
                // text subtitles stay at the bottom of the window when the video is zoomed (0.7)
                new("sub-ass-force-margins", "yes"),
                new("sub-margin-y", subtitleMargin.ToString()),
                new("alang", audioLanguage ?? ""),
                new("screenshot-format", "png"),
                // a light compression keeps a 4K frame well under a second
                new("screenshot-png-compression", "3"),
                new("screenshot-high-bit-depth", "no"),
                // compiled shaders survive the process: the first video of a run skips ~200 ms of compiling
                new("gpu-shader-cache", "yes"),
                new("gpu-shader-cache-dir", shaders),
                // mpv's own log, to see where a slow start goes
                new("log-file", Environment.GetEnvironmentVariable(PerfLog.MpvVariable) ?? ""),
            ], SynchronizationContext.Current);
        }
        catch (MpvException e)
        {
            if (Path != null) Failed?.Invoke(Path, e.Message);
            return null;
        }
        PerfLog.MediaEngine(Stopwatch.GetElapsedTime(clock).TotalMilliseconds, warm);
        player.FileEnded += OnEnded;
        player.PlaybackRestarted += OnRestarted;
        player.FileLoaded += OnLoaded;
        player.FileLoaded += ReadChapters;
        player.FileLoaded += () =>
        {
            ReadTracks();
            TracksLoaded?.Invoke();
        };
        player.PropertyChanged += OnProperty;
        try
        {
            player.Observe("duration", MpvFormat.Double);
            player.Observe("pause", MpvFormat.Flag);
            player.Observe("eof-reached", MpvFormat.Flag);
            player.Observe("volume", MpvFormat.Double);
            player.Observe("mute", MpvFormat.Flag);
            player.Observe("aid", MpvFormat.String);
            player.Observe("sid", MpvFormat.String);
            player.Observe("track-list/count", MpvFormat.Int64);
            player.Observe("sub-delay", MpvFormat.Double);
            player.Observe("sub-scale", MpvFormat.Double);
            player.Observe("dwidth", MpvFormat.Int64);
            player.Observe("dheight", MpvFormat.Int64);
        }
        catch (MpvException)
        {
        }
        return player;
    }

    private void OnProperty(string name, object? value)
    {
        switch (name)
        {
            case "duration": Duration = value as double? ?? 0; break;
            case "pause":
                Paused = value is true;
                side?.Pause(Paused);
                break;
            case "eof-reached":
                var ended = value is true && !AtEnd;
                var resumed = value is not true && AtEnd;
                AtEnd = value is true;
                if (resumed && Path != null) Dispatcher.BeginInvoke(() => Resumed?.Invoke());
                if (ended && !IsAnimation && Path != null && queued == null) Dispatcher.BeginInvoke(() => Ended?.Invoke());
                break;
            case "volume" when value is double v:
                volume = Math.Round(v);
                side?.SetVolume(volume, Muted);
                break;
            case "mute":
                Muted = value is true;
                side?.SetVolume(volume, Muted);
                break;
            case "aid":
                ReadTracks();
                FollowSound(moved: false);
                break;
            case "sid" or "track-list/count": ReadTracks(); break;
            case "sub-delay": SubtitleDelay = value as double? ?? 0; break;
            case "sub-scale": SubtitleScale = value as double? ?? 1; break;
            case "dwidth" or "dheight": FrameSized?.Invoke(); break;
            default: return;
        }
        Changed?.Invoke();
    }

    private void ReadChapters()
    {
        if (player == null) return;
        var chapters = new List<MediaChapter>();
        try
        {
            var count = player.GetLong("chapter-list/count") ?? 0;
            for (var i = 0; i < count; i++)
            {
                if (player.GetDouble($"chapter-list/{i}/time") is not { } time) continue;
                chapters.Add(new MediaChapter(time, player.GetString($"chapter-list/{i}/title")));
            }
        }
        catch (MpvException)
        {
        }
        Chapters = chapters;
        Changed?.Invoke();
    }

    private void ReadTracks()
    {
        if (player == null) return;
        var tracks = new List<MediaTrack>();
        try
        {
            var count = player.GetLong("track-list/count") ?? 0;
            for (var i = 0; i < count; i++)
            {
                var kind = player.GetString($"track-list/{i}/type") switch
                {
                    "audio" => TrackKind.Audio,
                    "sub" => TrackKind.Subtitle,
                    "video" => TrackKind.Video,
                    _ => (TrackKind?)null,
                };
                if (kind == null || player.GetLong($"track-list/{i}/id") is not { } id) continue;
                tracks.Add(new MediaTrack(id, kind.Value, player.GetString($"track-list/{i}/lang"), player.GetString($"track-list/{i}/title"),
                    player.GetFlag($"track-list/{i}/external") == true, player.GetFlag($"track-list/{i}/selected") == true));
            }
        }
        catch (MpvException)
        {
        }
        Tracks = tracks;
        Changed?.Invoke();
    }

    private void ClearState()
    {
        Duration = 0;
        AtEnd = false;
        Chapters = [];
        Tracks = [];
        Changed?.Invoke();
    }

    private static string Invariant(double value) => value.ToString(CultureInfo.InvariantCulture);

    private void OnEnded(MpvEndFile end)
    {
        // an error of a file that was already replaced by the next one is old news
        if (end.Reason != MpvEndReason.Error || Path == null || player?.GetString("playlist/0/filename") != Path) return;
        Failed?.Invoke(Path, end.ErrorText ?? "playback failed");
    }

    private void OnLoaded()
    {
        if (player is not { } p) return;
        try
        {
            // a resume point is for this file only, not the queued one
            if (startAt != null) p.Set("start", "none");
            if (queued == null || !string.Equals(p.GetString("path"), queued, StringComparison.OrdinalIgnoreCase)) return;
            Path = queued;
            queued = null;
            startAt = null;
            Tags = null;
            started = Stopwatch.GetTimestamp();
            restarted = false;
            AtEnd = false;
            // the finished song leaves the list, the playing one is first again
            p.Command("playlist-clear");
        }
        catch (MpvException)
        {
            return;
        }
        var path = Path;
        Dispatcher.BeginInvoke(() => Advanced?.Invoke(path));
    }

    // what the info panel tells about the playing file
    public MediaFacts? Facts()
    {
        if (player is not { } p || Path == null || IsAnimation) return null;
        try
        {
            // a song's cover is a video track of one picture
            var video = !audioOnly && p.GetFlag("current-tracks/video/image") != true;
            return new MediaFacts(
                p.GetDouble("duration") ?? Duration,
                p.GetLong("file-size"),
                video ? p.GetString("current-tracks/video/codec") : null,
                video ? p.GetLong("current-tracks/video/demux-w") ?? p.GetLong("video-params/w") : null,
                video ? p.GetLong("current-tracks/video/demux-h") ?? p.GetLong("video-params/h") : null,
                video ? p.GetDouble("current-tracks/video/demux-fps") ?? p.GetDouble("container-fps") : null,
                p.GetString("current-tracks/audio/codec"),
                p.GetString("audio-params/format"),
                p.GetLong("current-tracks/audio/demux-samplerate") ?? p.GetLong("audio-params/samplerate"),
                p.GetLong("current-tracks/audio/demux-channel-count") ?? p.GetLong("audio-params/channel-count"));
        }
        catch (MpvException)
        {
            return null;
        }
    }

    public string? MetadataTag(string key)
    {
        if (player is not { } p || Path == null) return null;
        try
        {
            return p.GetString($"metadata/by-key/{key}") is { Length: > 0 } value ? AudioTags.FixEncoding(value.Trim()) : null;
        }
        catch (MpvException)
        {
            return null;
        }
    }

    private void ReadTags()
    {
        if (player is not { } p || Path is not { } path || IsAnimation) return;
        try
        {
            string? Tag(string key) => p.GetString($"metadata/by-key/{key}") is { Length: > 0 } value ? AudioTags.FixEncoding(value.Trim()) : null;
            var title = Tag("title") ?? System.IO.Path.GetFileNameWithoutExtension(path);
            var artist = Tag("artist") ?? Tag("album_artist");
            var year = AudioTags.YearOf(Tag("date") ?? Tag("year") ?? Tag("originaldate"));
            var format = AudioTags.FormatLabel(p.GetString("current-tracks/audio/codec"), p.GetString("audio-params/format"),
                p.GetLong("current-tracks/audio/demux-samplerate") ?? p.GetLong("audio-params/samplerate"),
                p.GetLong("current-tracks/audio/demux-bitrate") ?? (long?)p.GetDouble("audio-bitrate"));
            Tags = new AudioTags(title, artist, Tag("album"), year, format);
        }
        catch (MpvException)
        {
            return;
        }
        TagsRead?.Invoke();
    }

    private void OnRestarted()
    {
        FollowSound(moved: true);
        if (restarted || Path == null) return;
        restarted = true;
        if (audioOnly) ReadTags();
        // a next file of the same size changes no size property
        FrameSized?.Invoke();
        Playing?.Invoke(Path, Stopwatch.GetElapsedTime(started).TotalMilliseconds, player?.GetDouble("duration") ?? 0);
    }
}

public sealed record MediaChapter(double Time, string? Title);

public sealed class VideoSurface : HwndHost
{
    private const string ClassName = "PlayerPlus.VideoSurface";
    private static readonly Lazy<bool> Registered = new(() => User32.RegisterBlackWindowClass(ClassName));

    public event Action? Built;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var hwnd = User32.CreateWindowEx(0, Registered.Value ? ClassName : "static", null,
            User32.WS_CHILD | User32.WS_VISIBLE | User32.WS_CLIPSIBLINGS | User32.WS_CLIPCHILDREN,
            0, 0, 1, 1, parent.Handle, 0, User32.ExeModule, 0);
        Built?.Invoke();
        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd) => User32.DestroyWindow(hwnd.Handle);
}
