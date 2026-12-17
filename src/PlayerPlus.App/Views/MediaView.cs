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

    private MpvPlayer? player;
    private long started;
    private bool restarted;

    public MediaView()
    {
        Background = Brushes.Black;
        Content = Surface;
        // on a cold start the file comes before the window is on screen
        Surface.Built += () => Dispatcher.BeginInvoke(() =>
        {
            if (Path != null && player == null) Play(Path, IsAnimation);
        });
    }

    public VideoSurface Surface { get; } = new();

    // the file mpv was asked for last; null once stopped
    public string? Path { get; private set; }

    public bool IsAnimation { get; private set; }

    public event Action<string, string>? Failed;
    public event Action<string, double, double>? Playing;

    // an animated photo loops, is never stretched above 100% and sits on the photo background
    public void Play(string path, bool animation = false)
    {
        Path = path;
        IsAnimation = animation;
        started = Stopwatch.GetTimestamp();
        restarted = false;
        if (Player() is not { } mpv) return;
        try
        {
            // pause is global in mpv, a new file starts playing
            mpv.Set("pause", false);
            mpv.Set("loop-file", animation ? "inf" : "no");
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

    // the pause state after the toggle
    public bool TogglePause()
    {
        Try(p => p.Command("cycle", "pause"));
        return player?.GetFlag("pause") == true;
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

    private void Stop(bool wait)
    {
        Path = null;
        IsAnimation = false;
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
                new("volume-max", "200"),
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
        return player;
    }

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
