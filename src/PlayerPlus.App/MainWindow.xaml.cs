using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using PlayerPlus.Interop;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.App;

public partial class MainWindow : Window
{
    // until the format table of 1.4
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif", ".jxl", ".ico",
    };

    private ChromeWindow? chrome;
    private ChromeState state = new(ChromeMode.Empty, "Player+", "", 0, 0);
    private WindowState shownState;
    private bool placed;
    private bool prewarming;
    private bool exiting;
    private nint focusBeforePrewarm;

    public MainWindow()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => chrome?.Follow(IsVisible);
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, CreateChrome);
    }

    internal nint Hwnd { get; private set; }

    internal void Open(OpenRequest request)
    {
        if (request.HasFlag(OpenRequest.ExitFlag))
        {
            Exit();
            return;
        }

        var files = request.Files;
        if (files.Count == 0 && request.HasFlag(OpenRequest.BackgroundFlag))
        {
            // once shown or warmed there is nothing left to warm
            if (!placed) Prewarm();
            return;
        }

        if (files.Count > 0) ShowContent(files[0], files.Count);

        if (prewarming) EndPrewarm();
        if (!placed) Center();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Activate();
        PerfLog.Shown(request);
    }

    internal void Exit()
    {
        exiting = true;
        Close();
        Application.Current.Shutdown();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Hwnd = new WindowInteropHelper(this).Handle;
        Dwmapi.RoundCorners(Hwnd);
        // the frame DWM animates on maximize/minimize is light otherwise
        Dwmapi.UseDarkFrame(Hwnd);
        HwndSource.FromHwnd(Hwnd).AddHook(Hook);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!exiting)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case User32.WM_WINDOWPOSCHANGED:
                var now = User32.IsIconic(hwnd) ? WindowState.Minimized
                    : User32.IsZoomed(hwnd) ? WindowState.Maximized
                    : WindowState.Normal;
                if (now != shownState)
                {
                    shownState = now;
                    chrome?.HoldForAnimation(now == WindowState.Minimized);
                }
                chrome?.Sync();
                break;
            // runs before the WindowChrome hook, which would take the whole window
            case User32.WM_NCCALCSIZE when wParam != 0 && User32.IsZoomed(hwnd):
                User32.ClipToWorkArea(lParam);
                handled = true;
                break;
        }
        return 0;
    }

    // the overlay costs ~200 ms on a cold start, so the content goes on screen first
    private void CreateChrome()
    {
        chrome = new ChromeWindow(this) { Owner = this };
        chrome.Apply(state);
        if (prewarming)
        {
            chrome.Cloak(true);
            chrome.ContentRendered += HideAfterPrewarm;
        }
        if (IsVisible) chrome.Follow(true);
    }

    private void ShowContent(string path, int count)
    {
        Title = $"{Path.GetFileName(path)} — Player+";
        var mode = ImageExtensions.Contains(Path.GetExtension(path)) ? ChromeMode.Photo : ChromeMode.Video;
        EmptyHint.Visibility = Visibility.Collapsed;
        ImageHost.Visibility = mode == ChromeMode.Photo ? Visibility.Visible : Visibility.Collapsed;
        MediaHost.Visibility = mode == ChromeMode.Video ? Visibility.Visible : Visibility.Collapsed;

        if (chrome != null && state.Mode != ChromeMode.Empty && state.Mode != mode)
            chrome.ShowToast(mode == ChromeMode.Photo ? "Photo view" : "Media view");
        state = new ChromeState(mode, Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", 1, count);
        chrome?.Apply(state);
    }

    // the first activated Show costs ~80 ms more than later ones, so pay it hidden by DWM cloak
    private void Prewarm()
    {
        prewarming = true;
        Center();
        ShowInTaskbar = false;
        focusBeforePrewarm = User32.GetForegroundWindow();
        Dwmapi.Cloak(new WindowInteropHelper(this).EnsureHandle(), true);
        Show();
    }

    private void HideAfterPrewarm(object? sender, EventArgs e)
    {
        chrome!.ContentRendered -= HideAfterPrewarm;
        if (!prewarming) return;
        Hide();
        EndPrewarm();
        if (focusBeforePrewarm != 0) User32.SetForegroundWindow(focusBeforePrewarm);
    }

    private void EndPrewarm()
    {
        prewarming = false;
        ShowActivated = true;
        ShowInTaskbar = true;
        Dwmapi.Cloak(Hwnd, false);
        chrome?.Cloak(false);
    }

    private void Center()
    {
        WindowStartupLocation = WindowStartupLocation.Manual;
        placed = true;
        if (TestScreen() is { } at)
        {
            CenterOnScreenAt(at.X, at.Y);
            return;
        }
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;
    }

    // test scripts keep their windows on a screen the user is not working on
    private static (int X, int Y)? TestScreen()
    {
        var parts = Environment.GetEnvironmentVariable("PLAYERPLUS_TEST_SCREEN")?.Split(',');
        return parts is [var x, var y] && int.TryParse(x, out var px) && int.TryParse(y, out var py) ? (px, py) : null;
    }

    private void CenterOnScreenAt(int x, int y)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var area = User32.WorkAreaAt(x, y);
        User32.GetWindowRect(hwnd, out var r);
        User32.SetWindowPos(hwnd, 0, area.Left + (area.Width - r.Width) / 2, area.Top + (area.Height - r.Height) / 2, 0, 0,
            User32.SWP_NOSIZE | User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
    }
}
