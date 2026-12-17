using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PlayerPlus.Imaging;
using PlayerPlus.Interop;
using PlayerPlus.Media;

namespace PlayerPlus.App.Views;

public sealed class MediaView : UserControl
{
    private static readonly TimeSpan ReleaseWait = TimeSpan.FromSeconds(2);
    private const string PhotoBackground = "#0D0D0D";
    public const double MaxVolume = 200;

    private MpvPlayer? player;
    private long started;
    private bool restarted;
    private double volume = 100;
    private double speed = 1;
    private double? startAt;

    public MediaView()
    {
        Background = Brushes.Black;
        Content = Surface;
        // on a cold start the file comes before the window is on screen
        Surface.Built += () => Dispatcher.BeginInvoke(() =>
        {
            if (Path != null && player == null) Play(Path, IsAnimation, startAt);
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

    // the chosen speed holds for the next files, an animation always plays at 1×
    public double Speed => speed;

    public bool Muted { get; private set; }

    public IReadOnlyList<MediaChapter> Chapters { get; private set; } = [];

    public event Action<string, string>? Failed;
    public event Action<string, double, double>? Playing;
    // pause, volume, duration or chapters moved
    public event Action? Changed;
    // a video or song is left: path, position and duration, for the place to come back to
    public event Action<string, double, double>? Leaving;
    // a video or song played to its end, not an animation
    public event Action? Ended;

    // an animated photo loops, is never stretched above 100% and sits on the photo background
    public void Play(string path, bool animation = false, double? start = null)
    {
        Leave();
        Path = path;
        startAt = start;
        IsAnimation = animation;
        ClearState();
        started = Stopwatch.GetTimestamp();
        restarted = false;
        if (Player() is not { } mpv) return;
        try
        {
            // pause is global in mpv, a new file starts playing
            mpv.Set("pause", false);
            mpv.Set("loop-file", animation ? "inf" : "no");
            mpv.Set("speed", animation ? 1.0 : speed);
            mpv.Set("start", start is { } at ? Invariant(at) : "none");
            mpv.Set("video-unscaled", animation ? "downscale-big" : "no");
            mpv.Set("background-color", animation ? PhotoBackground : "#000000");
            mpv.Set("video-zoom", 0.0);
            mpv.Set("video-pan-x", 0.0);
            mpv.Set("video-pan-y", 0.0);
            mpv.Load(path);
        }
        catch (MpvException e)
        {
            Failed?.Invoke(path, e.Message);
        }
    }

    public void Stop() => Stop(wait: false);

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
        if (!IsAnimation) Try(p => p.Set("speed", value));
        Changed?.Invoke();
    }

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

    public void FrameStep(bool forward) => Try(p => p.Command(forward ? "frame-step" : "frame-back-step"));

    // loads libmpv off the UI thread and starts the engine, so the first video only loads its file
    public void Warm()
    {
        if (player != null) return;
        Task.Run(() => MpvLibrary.TryLoad(out _)).ContinueWith(t =>
        {
            if (t.Result) Dispatcher.BeginInvoke(() => Player());
        }, TaskScheduler.Default);
    }

    public void Shutdown()
    {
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
        ClearState();
        Try(p =>
        {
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
        try
        {
            player = new MpvPlayer(
            [
                new("wid", wid.ToString(CultureInfo.InvariantCulture)),
                new("vo", "gpu-next"),
                new("gpu-api", "d3d11"),
                new("hwdec", "auto-safe"),
                new("idle", "yes"),
                new("keep-open", "yes"),
                new("volume-max", Invariant(MaxVolume)),
                new("volume", Invariant(volume)),
                // scaletempo2 keeps the pitch at any speed
                new("audio-pitch-correction", "yes"),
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
        player.FileLoaded += ReadChapters;
        player.PropertyChanged += OnProperty;
        try
        {
            player.Observe("duration", MpvFormat.Double);
            player.Observe("pause", MpvFormat.Flag);
            player.Observe("eof-reached", MpvFormat.Flag);
            player.Observe("volume", MpvFormat.Double);
            player.Observe("mute", MpvFormat.Flag);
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
            case "pause": Paused = value is true; break;
            case "eof-reached":
                var ended = value is true && !AtEnd;
                AtEnd = value is true;
                if (ended && !IsAnimation && Path != null) Dispatcher.BeginInvoke(() => Ended?.Invoke());
                break;
            case "volume" when value is double v: volume = Math.Round(v); break;
            case "mute": Muted = value is true; break;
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

    private void ClearState()
    {
        Duration = 0;
        AtEnd = false;
        Chapters = [];
        Changed?.Invoke();
    }

    private static string Invariant(double value) => value.ToString(CultureInfo.InvariantCulture);

    private void OnEnded(MpvEndFile end)
    {
        // an error of a file that was already replaced by the next one is old news
        if (end.Reason != MpvEndReason.Error || Path == null || player?.GetString("playlist/0/filename") != Path) return;
        Failed?.Invoke(Path, end.ErrorText ?? "playback failed");
    }

    private void OnRestarted()
    {
        if (restarted || Path == null) return;
        restarted = true;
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
