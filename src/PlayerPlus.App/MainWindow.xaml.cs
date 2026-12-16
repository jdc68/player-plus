using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using PlayerPlus.Interop;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.App;

public partial class MainWindow : Window
{
    private bool placed;
    private bool prewarming;
    private bool exiting;
    private nint focusBeforePrewarm;

    public MainWindow()
    {
        InitializeComponent();
    }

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
            if (!IsVisible) Prewarm();
            return;
        }

        if (files.Count > 0)
        {
            Title = $"{Path.GetFileName(files[0])} — Player+";
            Placeholder.Text = string.Join(Environment.NewLine, files);
        }

        if (prewarming) EndPrewarm();
        if (!placed) Center();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Activate();
        PerfLog.Shown(request);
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

    // the first activated Show costs ~80 ms more than later ones, so pay it hidden by DWM cloak
    private void Prewarm()
    {
        prewarming = true;
        Center();
        ShowInTaskbar = false;
        focusBeforePrewarm = User32.GetForegroundWindow();
        Dwmapi.Cloak(new WindowInteropHelper(this).EnsureHandle(), true);
        ContentRendered += HideAfterPrewarm;
        Show();
    }

    private void HideAfterPrewarm(object? sender, EventArgs e)
    {
        ContentRendered -= HideAfterPrewarm;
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
        Dwmapi.Cloak(new WindowInteropHelper(this).Handle, false);
    }

    private void Center()
    {
        var area = SystemParameters.WorkArea;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = area.Left + (area.Width - Width) / 2;
        Top = area.Top + (area.Height - Height) / 2;
        placed = true;
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => Exit();

    private void Exit()
    {
        exiting = true;
        Close();
        Application.Current.Shutdown();
    }
}
