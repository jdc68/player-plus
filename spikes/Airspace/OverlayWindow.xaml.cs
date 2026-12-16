using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PlayerPlus.Spikes.Airspace;

public partial class OverlayWindow : Window
{
    private const double Edge = 6;
    private static readonly Geometry PauseGeometry = Geometry.Parse("M8.5,5 V19 M15.5,5 V19");
    private static readonly Geometry PlayGeometry = Geometry.Parse("M7.5,5.2 V18.8 C7.5,19.4 8.1,19.7 8.6,19.4 L19,12.6 C19.5,12.3 19.5,11.7 19,11.4 L8.6,4.6 C8.1,4.3 7.5,4.6 7.5,5.2 Z");

    private readonly MainWindow main;
    private readonly DispatcherTimer hide = new() { Interval = TimeSpan.FromSeconds(2) };
    private Point lastMouse = new(double.NaN, double.NaN);
    private bool seeking;
    private bool chromeShown = true;

    internal OverlayWindow(MainWindow main)
    {
        this.main = main;
        InitializeComponent();
        TitleText.Text = main.SourceName;
        SourceInitialized += (_, _) =>
        {
            Hwnd = new WindowInteropHelper(this).Handle;
            var ex = Win32.GetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE);
            Win32.SetWindowLongPtr(Hwnd, Win32.GWL_EXSTYLE, ex | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW);
        };
        hide.Tick += (_, _) => HideChrome();
        Root.MouseMove += OnMouseMove;
        Root.MouseLeftButtonDown += OnMouseDown;
        Root.PreviewMouseDown += (_, _) => main.ActivateIfNeeded();
        BtnPlay.Click += (_, _) => main.TogglePause();
        BtnFull.Click += (_, _) => main.ToggleFullscreen();
        BtnMin.Click += (_, _) => main.WindowState = WindowState.Minimized;
        BtnMax.Click += (_, _) => main.WindowState = main.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        BtnClose.Click += (_, _) => main.Close();
        SeekBar.PreviewMouseLeftButtonDown += (_, _) => seeking = true;
        SeekBar.PreviewMouseLeftButtonUp += (_, _) => { seeking = false; main.Seek(SeekBar.Value, exact: true); };
        SeekBar.ValueChanged += (_, e) => { if (seeking) main.Seek(e.NewValue, exact: false); };
        hide.Start();
    }

    public nint Hwnd { get; private set; }
    public bool AutoHide { get; set; } = true;

    internal void UpdateState(double time, double duration, bool paused)
    {
        if (duration > 0 && SeekBar.Maximum != duration) SeekBar.Maximum = duration;
        if (!seeking) SeekBar.Value = time;
        TimeText.Text = Format(time);
        DurText.Text = Format(duration);
        PlayIcon.Data = paused ? PlayGeometry : PauseGeometry;
        Stats.Text = $"syncs {main.SyncCount}";
    }

    internal void ShowChrome()
    {
        hide.Stop();
        hide.Start();
        Root.Cursor = null;
        if (chromeShown) return;
        chromeShown = true;
        Chrome.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
    }

    private void HideChrome()
    {
        hide.Stop();
        if (!AutoHide || seeking || !chromeShown || IsOverControls()) return;
        chromeShown = false;
        Chrome.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        if (Root.IsMouseOver) Root.Cursor = Cursors.None;
    }

    private bool IsOverControls() => BtnPlay.IsMouseOver || BtnFull.IsMouseOver || SeekBar.IsMouseOver
        || BtnMin.IsMouseOver || BtnMax.IsMouseOver || BtnClose.IsMouseOver;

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
            Win32.ReleaseCapture();
            Win32.SendMessage(main.Hwnd, Win32.WM_SYSCOMMAND, Win32.SC_SIZE + edge, 0);
        }
        else if (e.ClickCount == 2)
        {
            main.ToggleFullscreen();
        }
        else if (p.Y < 48 && !main.IsFullscreen)
        {
            Win32.ReleaseCapture();
            Win32.SendMessage(main.Hwnd, Win32.WM_SYSCOMMAND, Win32.SC_DRAGMOVE, 0);
        }
        e.Handled = true;
    }

    // WMSZ_* codes for SC_SIZE
    private int EdgeAt(Point p)
    {
        if (main.IsFullscreen || main.WindowState == WindowState.Maximized) return 0;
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

    internal Point PlayButtonScreenCenter() => BtnPlay.PointToScreen(new Point(BtnPlay.ActualWidth / 2, BtnPlay.ActualHeight / 2));

    internal void SetChromeVisible(bool visible)
    {
        Chrome.BeginAnimation(OpacityProperty, null);
        Chrome.Opacity = 1;
        Chrome.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
    }

    private static string Format(double s)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, s));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
    }
}
