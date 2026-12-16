using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

internal enum ChromeMode
{
    Empty,
    Photo,
    Video,
}

internal sealed record ChromeState(ChromeMode Mode, string Title, string Meta, int Position, int Count);

public partial class ChromeWindow : Window
{
    private const double Edge = 6;
    private const double CaptionHeight = 48;
    private const double CornerRadius = 8;

    private readonly MainWindow main;
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(2) };
    private nint hwnd;
    private Point lastMouse = new(double.NaN, double.NaN);
    private bool chromeShown;
    private ChromeMode mode;

    internal ChromeWindow(MainWindow main)
    {
        this.main = main;
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            var ex = User32.GetWindowLongPtr(hwnd, User32.GWL_EXSTYLE);
            User32.SetWindowLongPtr(hwnd, User32.GWL_EXSTYLE, ex | User32.WS_EX_NOACTIVATE | User32.WS_EX_TOOLWINDOW);
        };
        idle.Tick += (_, _) => HideChrome();
        Root.MouseMove += OnMouseMove;
        Root.MouseLeftButtonDown += OnMouseDown;
        Root.PreviewMouseDown += (_, _) => { if (!main.IsActive) main.Activate(); };
        Root.SizeChanged += (_, _) => UpdateClip();
        BtnMin.Click += (_, _) => main.WindowState = WindowState.Minimized;
        BtnMax.Click += (_, _) => ToggleMaximize();
        BtnClose.Click += (_, _) => main.Close();
        main.StateChanged += (_, _) => OnMainStateChanged();
        Chrome.Opacity = 0;
    }

    internal void Apply(ChromeState state)
    {
        mode = state.Mode;
        // Hidden, not Collapsed: the prewarm then builds both bars
        PhotoBar.Visibility = mode == ChromeMode.Photo ? Visibility.Visible : Visibility.Hidden;
        VideoBar.Visibility = mode == ChromeMode.Video ? Visibility.Visible : Visibility.Hidden;
        BottomScrim.Visibility = mode == ChromeMode.Empty ? Visibility.Hidden : Visibility.Visible;
        TitleText.Text = state.Title;
        MetaText.Text = state.Meta;
        CounterText.Text = $"{state.Position} / {state.Count}";
    }

    internal void ShowToast(string text) => ToastHost.Show(text);

    internal void Follow(bool visible)
    {
        if (visible)
        {
            Show();
            Sync();
            ShowChrome();
        }
        else
        {
            Hide();
        }
    }

    internal void Cloak(bool cloak) => Dwmapi.Cloak(new WindowInteropHelper(this).EnsureHandle(), cloak);

    internal void Sync()
    {
        if (hwnd == 0 || main.Hwnd == 0 || User32.IsIconic(main.Hwnd)) return;
        var r = User32.ClientScreenRect(main.Hwnd);
        User32.SetWindowPos(hwnd, 0, r.Left, r.Top, r.Width, r.Height,
            User32.SWP_NOACTIVATE | User32.SWP_NOZORDER | User32.SWP_NOOWNERZORDER);
    }

    private void ShowChrome()
    {
        idle.Stop();
        idle.Start();
        Root.Cursor = null;
        if (chromeShown) return;
        chromeShown = true;
        Chrome.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
    }

    private void HideChrome()
    {
        idle.Stop();
        if (!chromeShown || Menu.IsOpen || IsOverControls()) return;
        chromeShown = false;
        Chrome.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        if (mode == ChromeMode.Video && Root.IsMouseOver) Root.Cursor = Cursors.None;
    }

    private bool IsOverControls() => TopBar.IsMouseOver || PhotoBar.IsMouseOver || VideoBar.IsMouseOver;

    private void ToggleMaximize() =>
        main.WindowState = main.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnMainStateChanged()
    {
        var maximized = main.WindowState == WindowState.Maximized;
        BtnMax.Icon = (Geometry)FindResource(maximized ? "Icon.Restore" : "Icon.Maximize");
        BtnMax.ToolTip = maximized ? "Restore" : "Maximize";
        UpdateClip();
    }

    // DWM rounds the main window, the overlay has to follow
    private void UpdateClip()
    {
        Root.Clip = main.WindowState == WindowState.Maximized
            ? null
            : new RectangleGeometry(new Rect(Root.RenderSize), CornerRadius, CornerRadius);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Root);
        if (p == lastMouse) return;
        lastMouse = p;
        ShowChrome();
        Root.Cursor = EdgeAt(p) switch
        {
            1 or 2 => Cursors.SizeWE,
            3 or 6 => Cursors.SizeNS,
            4 or 8 => Cursors.SizeNWSE,
            5 or 7 => Cursors.SizeNESW,
            _ => null,
        };
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(Root);
        var edge = EdgeAt(p);
        if (edge != 0)
        {
            User32.ReleaseCapture();
            User32.SendMessage(main.Hwnd, User32.WM_SYSCOMMAND, User32.SC_SIZE + edge, 0);
        }
        else if (p.Y < CaptionHeight)
        {
            if (e.ClickCount == 2)
            {
                ToggleMaximize();
            }
            else
            {
                User32.ReleaseCapture();
                User32.SendMessage(main.Hwnd, User32.WM_SYSCOMMAND, User32.SC_DRAGMOVE, 0);
            }
        }
        e.Handled = true;
    }

    // WMSZ_* codes for SC_SIZE
    private int EdgeAt(Point p)
    {
        if (main.WindowState == WindowState.Maximized) return 0;
        bool l = p.X < Edge, r = p.X > Root.ActualWidth - Edge, t = p.Y < Edge, b = p.Y > Root.ActualHeight - Edge;
        return (l, r, t, b) switch
        {
            (true, _, true, _) => 4,
            (_, true, true, _) => 5,
            (true, _, _, true) => 7,
            (_, true, _, true) => 8,
            (true, _, _, _) => 1,
            (_, true, _, _) => 2,
            (_, _, true, _) => 3,
            (_, _, _, true) => 6,
            _ => 0,
        };
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => main.Exit();
}
