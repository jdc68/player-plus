using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace PlayerPlus.Spikes.Airspace;

internal sealed class MainWindow : Window
{
    private readonly MpvHost host = new();
    private readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly string source;
    private readonly string? selftestDir;
    private Win32.RECT savedRect;

    public MainWindow(string source, string? selftestDir)
    {
        this.source = source;
        this.selftestDir = selftestDir;
        Title = "Player+ airspace spike";
        Width = 1100;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.Black;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        });
        Content = host;
        host.Moved += SyncOverlay;
        SourceInitialized += (_, _) =>
        {
            Hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(Hwnd).AddHook(Hook);
        };
        Loaded += OnLoaded;
        Closing += (_, _) => StopMpv();
        PreviewKeyDown += OnKey;
        poll.Tick += (_, _) => Poll();
    }

    public nint Hwnd { get; private set; }
    public string SourceName => System.IO.Path.GetFileName(source) is { Length: > 0 } n ? n : source;
    public nint Ctx { get; private set; }
    public OverlayWindow? Overlay { get; private set; }
    public bool IsFullscreen { get; private set; }
    public int SyncCount { get; private set; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        StartMpv();
        Overlay = new OverlayWindow(this) { Owner = this };
        Overlay.Show();
        SyncOverlay();
        poll.Start();
        Focus();
        if (selftestDir != null) _ = SelfTest.RunAsync(this, selftestDir);
    }

    private void StartMpv()
    {
        Ctx = Mpv.mpv_create();
        if (Ctx == 0) throw new InvalidOperationException("mpv_create failed");
        Mpv.Set(Ctx, "wid", host.Child.ToString(CultureInfo.InvariantCulture));
        Mpv.Set(Ctx, "vo", "gpu-next");
        Mpv.Set(Ctx, "gpu-api", "d3d11");
        Mpv.Set(Ctx, "hwdec", "auto-safe");
        Mpv.Set(Ctx, "keep-open", "yes");
        Mpv.Set(Ctx, "idle", "yes");
        Mpv.Set(Ctx, "loop-file", "inf");
        Mpv.Set(Ctx, "osc", "no");
        Mpv.Set(Ctx, "input-default-bindings", "no");
        Mpv.Set(Ctx, "input-vo-keyboard", "no");
        Mpv.Set(Ctx, "input-cursor", "no");
        Mpv.Set(Ctx, "cursor-autohide", "no");
        var rc = Mpv.mpv_initialize(Ctx);
        if (rc < 0) throw new InvalidOperationException($"mpv_initialize failed: {rc}");
        Mpv.Command(Ctx, "loadfile", source);
    }

    private void StopMpv()
    {
        poll.Stop();
        if (Ctx == 0) return;
        Mpv.mpv_terminate_destroy(Ctx);
        Ctx = 0;
    }

    private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32.WM_WINDOWPOSCHANGED) SyncOverlay();
        return 0;
    }

    public Win32.RECT ClientScreenRect()
    {
        Win32.GetClientRect(Hwnd, out var c);
        var p = new Win32.POINT();
        Win32.ClientToScreen(Hwnd, ref p);
        return new Win32.RECT(p.X, p.Y, p.X + c.Right, p.Y + c.Bottom);
    }

    public void SyncOverlay()
    {
        if (Overlay == null || Overlay.Hwnd == 0 || Hwnd == 0 || Win32.IsIconic(Hwnd)) return;
        var r = ClientScreenRect();
        Win32.SetWindowPos(Overlay.Hwnd, 0, r.Left, r.Top, r.Width, r.Height,
            Win32.SWP_NOACTIVATE | Win32.SWP_NOZORDER | Win32.SWP_NOOWNERZORDER);
        SyncCount++;
    }

    public void ToggleFullscreen()
    {
        if (!IsFullscreen)
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            Win32.GetWindowRect(Hwnd, out savedRect);
            var m = Win32.MonitorRect(Hwnd);
            IsFullscreen = true;
            Win32.SetWindowPos(Hwnd, 0, m.Left, m.Top, m.Width, m.Height, Win32.SWP_NOZORDER | Win32.SWP_NOOWNERZORDER | Win32.SWP_FRAMECHANGED);
        }
        else
        {
            IsFullscreen = false;
            var r = savedRect;
            Win32.SetWindowPos(Hwnd, 0, r.Left, r.Top, r.Width, r.Height, Win32.SWP_NOZORDER | Win32.SWP_NOOWNERZORDER | Win32.SWP_FRAMECHANGED);
        }
    }

    public void TogglePause() => Mpv.Command(Ctx, "cycle", "pause");

    public void Seek(double seconds, bool exact) =>
        Mpv.Command(Ctx, "seek", seconds.ToString(CultureInfo.InvariantCulture), exact ? "absolute+exact" : "absolute+keyframes");

    public void ActivateIfNeeded()
    {
        if (!IsActive) Activate();
    }

    private void Poll()
    {
        if (Ctx == 0 || Overlay == null) return;
        Overlay.UpdateState(
            Mpv.GetDouble(Ctx, "time-pos") ?? 0,
            Mpv.GetDouble(Ctx, "duration") ?? 0,
            Mpv.GetFlag(Ctx, "pause") ?? false);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space: TogglePause(); break;
            case Key.F: ToggleFullscreen(); break;
            case Key.Escape when IsFullscreen: ToggleFullscreen(); break;
            case Key.Left: Mpv.Command(Ctx, "seek", "-5"); break;
            case Key.Right: Mpv.Command(Ctx, "seek", "5"); break;
            default: return;
        }
        Overlay?.ShowChrome();
        e.Handled = true;
    }
}
