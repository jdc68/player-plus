using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using PlayerPlus.App.Panels;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;
using PlayerPlus.Interop;
using System.Windows.Interop;

namespace PlayerPlus.App.Views;

public partial class FolderDrawer : UserControl
{
    public const double DrawerWidth = 300;

    private readonly Window window;
    private FolderModel? model;
    private bool syncingChips;

    private ScrollBar? scrollBar;

    // the overlay's resize edge lies over the bar, the bar wins while there is something to scroll
    internal bool OnScrollBar(int screenX, int screenY)
    {
        if (!IsVisible) return false;
        if (scrollBar == null && VisualTreeHelper.GetChildrenCount(List) > 0 && VisualTreeHelper.GetChild(List, 0) is ScrollViewer viewer)
            scrollBar = viewer.Template.FindName("PART_VerticalScrollBar", viewer) as ScrollBar;
        if (scrollBar is not { IsVisible: true, Maximum: > 0 }) return false;
        var p = scrollBar.PointFromScreen(new Point(screenX, screenY));
        // the bottom corner still resizes
        return p.X >= 0 && p.X < scrollBar.ActualWidth && p.Y >= 0 && p.Y < scrollBar.ActualHeight - 12;
    }

    internal FolderDrawer(Window window)
    {
        this.window = window;
        InitializeComponent();
        Binder = new PanelBinder(List);

        Header.MouseLeftButtonDown += OnHeaderDown;
        BtnPin.Click += (_, _) => (window as MainWindow)?.TogglePin();
        BtnMin.Click += (_, _) => window.WindowState = WindowState.Minimized;
        BtnMax.Click += (_, _) => ToggleMaximize();
        BtnClose.Click += (_, _) => window.Close();
        window.StateChanged += (_, _) => UpdateMaxButton();
        UpdateMaxButton();

        ChipAll.Checked += (_, _) => SetKind(null);
        ChipPhoto.Checked += (_, _) => SetKind(MediaKind.Photo);
        ChipVideo.Checked += (_, _) => SetKind(MediaKind.Video);
        ChipAudio.Checked += (_, _) => SetKind(MediaKind.Audio);

        BtnClearFilter.Click += (_, _) => EndFilter(clear: true);
    }

    internal PanelBinder Binder { get; }

    internal void SetPinned(bool pinned) => ChromeWindow.ShowPin(BtnPin, pinned);

    internal bool IsFiltering { get; private set; }

    internal void Show(FolderModel folder)
    {
        if (folder != model) IsFiltering = false;
        model = folder;
        FolderName.Text = Path.GetFileName(folder.Folder) is { Length: > 0 } name ? name : folder.Folder;
        FolderPath.Text = Path.GetDirectoryName(folder.Folder) ?? "";
        Refresh();
    }

    internal void Refresh()
    {
        if (model == null) return;
        syncingChips = true;
        (model.Filter switch
        {
            MediaKind.Photo => ChipPhoto,
            MediaKind.Video => ChipVideo,
            MediaKind.Audio => ChipAudio,
            _ => ChipAll,
        }).IsChecked = true;
        syncingChips = false;

        CountText.Text = model.Items.Count.ToString();
        FilterRow.Visibility = IsFiltering || model.NameFilter.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // the bar marks where typing goes
        FilterText.Text = IsFiltering ? model.NameFilter + "▏" : model.NameFilter;
        Binder.SetItems(model.Items);
    }

    // only the list changes, what plays keeps playing until a file is picked
    private void SetKind(MediaKind? kind)
    {
        if (!syncingChips && model != null) model.Filter = kind;
    }

    // Ctrl+F; typed text goes here until Esc or Enter
    internal void BeginFilter()
    {
        if (model == null || Visibility != Visibility.Visible) return;
        IsFiltering = true;
        Refresh();
    }

    internal void TypeFilter(string text)
    {
        if (model != null) SetNameFilter(model.NameFilter + text);
    }

    // Esc drops the filter, Enter keeps it, Backspace erases
    internal bool FilterKey(Key key)
    {
        if (model == null) return false;
        switch (key)
        {
            case Key.Escape:
                EndFilter(clear: true);
                return true;
            case Key.Enter:
                EndFilter(clear: false);
                return true;
            case Key.Back:
                if (model.NameFilter.Length > 0) SetNameFilter(model.NameFilter[..^1]);
                return true;
            default:
                return false;
        }
    }

    internal void EndFilter(bool clear)
    {
        IsFiltering = false;
        if (clear) SetNameFilter("");
        Refresh();
    }

    private void SetNameFilter(string text)
    {
        if (model != null) model.NameFilter = text;
    }

    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            ToggleMaximize();
        else
        {
            // the drawer sits in the overlay, the main window is what moves
            User32.ReleaseCapture();
            User32.SendMessage(new WindowInteropHelper(window).Handle, User32.WM_SYSCOMMAND, User32.SC_DRAGMOVE, 0);
        }
    }

    // the player's own toggle knows about full screen
    private void ToggleMaximize()
    {
        if (window is MainWindow main) main.ToggleMaximize();
        else window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    internal void UpdateMaxButton()
    {
        var maximized = window.WindowState == WindowState.Maximized || window is MainWindow { IsFullscreen: true };
        BtnMax.Icon = (Geometry)FindResource(maximized ? "Icon.Restore" : "Icon.Maximize");
        BtnMax.ToolTip = maximized ? "Restore" : "Maximize";
    }
}
