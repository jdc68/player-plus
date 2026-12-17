using System.Diagnostics;
using System.Windows;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private User32.WINDOWPLACEMENT? windowed;
    // our own restore and maximize: no DWM animation, no overlay hold
    private bool switchingScreen;

    internal bool IsFullscreen => windowed != null;

    // in full screen the restore button goes back to the small window, whatever was before
    internal void ToggleMaximize()
    {
        if (IsFullscreen) LeaveFullscreen(toNormal: true);
        else WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    internal void ToggleFullscreen()
    {
        if (IsFullscreen) LeaveFullscreen();
        else EnterFullscreen();
    }

    // the window keeps its caption style and only covers the monitor; a maximized one is restored first, Windows pins it otherwise
    private void EnterFullscreen()
    {
        if (IsFullscreen || state.Mode == ChromeMode.Empty || !IsVisible || WindowState == WindowState.Minimized) return;
        var started = Stopwatch.GetTimestamp();
        windowed = User32.Placement(Hwnd);
        var maximized = WindowState == WindowState.Maximized;
        var screen = User32.MonitorRect(Hwnd);
        Quietly(() =>
        {
            if (maximized) User32.ShowWindow(Hwnd, User32.SW_RESTORE);
            Dwmapi.RoundCorners(Hwnd, false);
            User32.SetWindowPos(Hwnd, 0, screen.Left, screen.Top, screen.Width, screen.Height,
                User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | User32.SWP_FRAMECHANGED);
        });
        ShellDesktop.MarkFullscreen(Hwnd, true);
        chrome?.SetFullscreen(true);
        drawer?.UpdateMaxButton();
        PerfLog.Fullscreen(started, entered: true);
    }

    private void LeaveFullscreen(bool toNormal = false)
    {
        if (windowed is not { } placement) return;
        var started = Stopwatch.GetTimestamp();
        if (toNormal) placement.ShowCmd = User32.SW_SHOWNORMAL;
        EndFullscreen();
        Quietly(() => User32.SetWindowPlacement(Hwnd, placement));
        PerfLog.Fullscreen(started, entered: false);
    }

    private void EndFullscreen()
    {
        windowed = null;
        ShellDesktop.MarkFullscreen(Hwnd, false);
        Dwmapi.RoundCorners(Hwnd);
        chrome?.SetFullscreen(false);
        drawer?.UpdateMaxButton();
    }

    private void Quietly(Action change)
    {
        switchingScreen = true;
        Dwmapi.Animate(Hwnd, false);
        try
        {
            change();
        }
        finally
        {
            Dwmapi.Animate(Hwnd, true);
            switchingScreen = false;
        }
    }

    // maximize or restore from the window buttons ends full screen where Windows puts the window
    private void OnStateForFullscreen()
    {
        if (!switchingScreen && IsFullscreen && WindowState != WindowState.Minimized && WindowState != WindowState.Normal) EndFullscreen();
    }

    // Esc gets out of whatever took over the screen, else closes the info panel
    private void Escape()
    {
        if (IsFullscreen || InSlideshow)
        {
            LeaveFullscreen();
            StopSlideshow(toast: true);
            return;
        }
        if (infoShown) ToggleInfo();
    }
}
