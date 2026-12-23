using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.IO;
using PlayerPlus.App.Panels;
using PlayerPlus.App.Views;
using PlayerPlus.Core.Input;
using PlayerPlus.Core.Recent;
using PlayerPlus.Imaging;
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
    private const double Corner = 16;
    private const double CaptionHeight = 48;
    private const double CornerRadius = 8;
    private const double FilmItemWidth = 60;
    // about a thumbnail and a half fades out at an edge with more photos behind it
    private const double FilmFade = 90;
    private const double FoldMs = 160;
    private const int StartRecentCount = 8;
    private const int MenuRecentCount = 5;
    private const double DragThreshold = 4;

    private readonly MainWindow main;
    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(2) };
    // a bit longer than the system maximize/minimize animation
    private readonly DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer peekIn = new();
    private readonly DispatcherTimer peekOut = new();
    private nint hwnd;
    private bool prewarmCloaked;
    private Point lastMouse = new(double.NaN, double.NaN);
    private bool chromeShown;
    private ChromeMode mode;
    private int counterWidthFor = -1;
    private Point? press;
    private bool panning;
    private readonly List<MenuItem> recentItems = [];

    internal ChromeWindow(MainWindow main)
    {
        this.main = main;
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(this).Handle;
            var ex = User32.GetWindowLongPtr(hwnd, User32.GWL_EXSTYLE);
            User32.SetWindowLongPtr(hwnd, User32.GWL_EXSTYLE, ex | User32.WS_EX_NOACTIVATE | User32.WS_EX_TOOLWINDOW);
            // the overlay covers the player, so most clicks while About is open land here
            HwndSource.FromHwnd(hwnd).AddHook((nint _, int msg, nint _, nint lParam, ref bool handled) =>
            {
                if (msg != User32.WM_SETCURSOR || !main.CloseAboutOnClick(lParam)) return 0;
                handled = true;
                return 1;
            });
        };
        idle.Tick += (_, _) => HideChrome();
        settle.Tick += (_, _) => Settle();
        peekIn.Tick += (_, _) => PeekIn();
        peekOut.Tick += (_, _) => PeekOut();
        Root.MouseMove += OnMouseMove;
        Root.MouseLeave += (_, _) =>
        {
            peekIn.Stop();
            // a cursor that ran past the edge may come back
            if (main.Peeking) Restart(peekOut, 800);
        };
        Root.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
        Root.MouseLeftButtonDown += OnMouseDown;
        Root.PreviewMouseDown += (_, _) => { if (!main.IsActive || User32.GetFocus() == 0) main.TakeKeyboard(); };
        Root.SizeChanged += (_, _) => UpdateClip();
        BtnPin.Click += (_, _) => main.TogglePin();
        BtnMin.Click += (_, _) => main.WindowState = WindowState.Minimized;
        BtnMax.Click += (_, _) => ToggleMaximize();
        BtnClose.Click += (_, _) => main.Close();
        main.StateChanged += (_, _) => OnMainStateChanged();
        BtnFilm.Click += (_, _) => main.TogglePanel();
        BtnPanelVideo.Click += (_, _) => main.TogglePanel();
        BtnPanelPhoto.Click += (_, _) => main.TogglePhotoSidebar();
        BtnCopy.Click += (_, _) => main.CopyFiles();
        BtnShowInFolder.Click += (_, _) => main.ShowInFolder();
        BtnDelete.Click += (_, _) => main.DeleteFiles();
        MenuCopy.Click += (_, _) => main.CopyFiles();
        MenuCopyPicture.Click += (_, _) => main.CopyPicture();
        MenuShowInFolder.Click += (_, _) => main.ShowInFolder();
        MenuDelete.Click += (_, _) => main.DeleteFiles();
        MenuSaveRotation.Click += (_, _) => main.SaveRotation();
        MenuFullscreen.Click += (_, _) => main.ToggleFullscreen();
        MenuSlideshow.Click += (_, _) => main.ToggleSlideshow();
        MenuInfo.Click += (_, _) => main.ToggleInfo();
        MenuWallpaper.Click += (_, _) => main.SetWallpaper();
        MenuScreenshot.Click += (_, _) => main.SaveScreenshot();
        MenuLoop.Click += (_, _) => main.ToggleLoop();
        MenuRotateVideo.Click += (_, _) => main.RotateVideo();
        MenuPip.Click += (_, _) => main.TogglePip();
        MenuOnTop.Click += (_, _) => main.TogglePin();
        BtnZoomOut.Click += (_, _) => main.Run(Command.ZoomOut);
        BtnFit.Click += (_, _) => main.Run(Command.ZoomFit);
        BtnZoomIn.Click += (_, _) => main.Run(Command.ZoomIn);
        BtnInfo.Click += (_, _) => main.ToggleInfo();
        BtnFullscreenPhoto.Click += (_, _) => main.ToggleFullscreen();
        BtnFullscreenVideo.Click += (_, _) => main.ToggleFullscreen();
        WirePlayback();
        WireAudio();
        BtnRotateLeft.Click += (_, _) => main.RotatePhoto(-1);
        BtnPhotoPrev.Click += (_, _) => main.Run(Command.PreviousFile);
        BtnPhotoNext.Click += (_, _) => main.Run(Command.NextFile);
        // a click on a disabled arrow is no double click on the photo or video
        CounterGroup.MouseLeftButtonDown += (_, e) => e.Handled = true;
        BtnRotateRight.Click += (_, _) => main.RotatePhoto(1);
        Menu.Opened += (_, _) => UpdateFileMenu();
        MenuOpenFile.Click += (_, _) => main.PickFile();
        MenuOpenFolder.Click += (_, _) => main.PickFolder();
        BtnOpenFile.Click += (_, _) => main.PickFile();
        BtnOpenFolder.Click += (_, _) => main.PickFolder();
        BtnCameraPreview.Click += (_, _) => OpenStore((StoreExtension)BtnCameraPreview.Tag);
        main.AcceptDrops(Root);
        Root.MouseWheel += (_, e) => e.Handled = !OverDrawer && main.HandleWheel(e.Delta, Root.PointToScreen(e.GetPosition(Root)));
        Root.SizeChanged += (_, _) => PlaceDrawer();
        VideoBar.SizeChanged += (_, _) => PlaceDrawer();
        PhotoBar.SizeChanged += (_, _) => PlaceDrawer();
        FilmPanel.SizeChanged += (_, _) => PlaceDrawer();
        VideoBar.IsVisibleChanged += (_, _) => PlaceDrawer();
        PhotoBar.IsVisibleChanged += (_, _) => PlaceDrawer();
        FilmPanel.IsVisibleChanged += (_, _) => PlaceDrawer();
        Root.MouseLeftButtonUp += (_, _) => EndPress();
        Root.LostMouseCapture += (_, _) => EndPress();
        FilmBinder = new PanelBinder(Film, FilmItemWidth, () => Chrome.Opacity > 0 && Film.IsVisible);
        Film.PreviewMouseWheel += OnFilmWheel;
        Film.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnFilmScrolled));
        Film.PreviewMouseLeftButtonDown += OnListMouseDown;
        // keys always go to the main window
        Root.PreviewGotKeyboardFocus += (_, e) => e.Handled = true;
        Chrome.Opacity = 0;
    }

    internal void Apply(ChromeState state)
    {
        mode = state.Mode;
        // Hidden, not Collapsed: the prewarm then builds both bars
        PhotoBar.Visibility = mode == ChromeMode.Photo ? Visibility.Visible : Visibility.Hidden;
        VideoBar.Visibility = mode == ChromeMode.Video ? Visibility.Visible : Visibility.Hidden;
        UpdateInfoButton();
        if (mode == ChromeMode.Video) UpdateMedia();
        BottomScrim.Visibility = mode == ChromeMode.Empty || audioLayout ? Visibility.Hidden : Visibility.Visible;
        TitleText.Text = state.Title;
        MetaText.Text = state.Meta;
        CounterText.Text = state.Count > 0 ? $"{(state.Position > 0 ? state.Position.ToString() : "–")} / {state.Count}" : "";
        CounterGroup.Visibility = state.Count > 0 ? Visibility.Visible : Visibility.Hidden;
        BtnPhotoPrev.IsEnabled = state.Position != 1;
        BtnPhotoNext.IsEnabled = state.Position != state.Count;
        // repeat all goes on past either end
        var wraps = audioLayout && App.Settings.Current.Repeat == Core.Playback.RepeatMode.All;
        BtnPrev.IsEnabled = state.Count > 0 && (wraps || state.Position != 1);
        BtnNext.IsEnabled = state.Count > 0 && (wraps || state.Position != state.Count);
        if (state.Count != counterWidthFor) FitCounter(state.Count);
    }

    // the arrows stay put while paging: room for the widest position of this count
    private void FitCounter(int count)
    {
        counterWidthFor = count;
        var text = new FormattedText($"{count} / {count}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(CounterText.FontFamily, CounterText.FontStyle, CounterText.FontWeight, CounterText.FontStretch),
            CounterText.FontSize, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        CounterText.MinWidth = Math.Ceiling(text.WidthIncludingTrailingWhitespace);
    }

    internal PanelBinder FilmBinder { get; }

    internal void SetDeletable(bool deletable)
    {
        BtnDelete.IsEnabled = deletable;
        BtnDelete.ToolTip = deletable ? ShortcutExtension.Text(Command.Delete, "Delete") : MainWindow.NoRecycleBin;
    }

    internal void ShowStart(bool show)
    {
        StartView.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        var recent = main.RecentFolders(StartRecentCount);
        StartRecent.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        StartRecentRows.Children.Clear();
        foreach (var entry in recent) StartRecentRows.Children.Add(RecentRow(entry));
    }

    private Button RecentRow(RecentEntry entry)
    {
        var name = new TextBlock { Text = FolderName(entry.Folder), TextTrimming = TextTrimming.CharacterEllipsis };
        var file = new TextBlock
        {
            Text = Path.GetFileName(entry.LastFile ?? ""),
            Margin = new Thickness(16, 0, 0, 0),
            MaxWidth = 160,
            FontSize = 12,
            Foreground = (Brush)FindResource("Brush.TextFaint"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(file, Dock.Right);
        var row = new Button
        {
            Style = (Style)FindResource("RecentRow"),
            Content = new DockPanel { Children = { file, name } },
            ToolTip = entry.Subfolders ? $"{entry.Folder} (with subfolders)" : entry.Folder,
        };
        row.Click += (_, _) => main.OpenRecent(entry);
        return row;
    }

    private void UpdateFileMenu()
    {
        var file = main.HasFile ? Visibility.Visible : Visibility.Collapsed;
        MenuCopySeparator.Visibility = MenuCopy.Visibility = MenuShowInFolder.Visibility = MenuDelete.Visibility = file;
        MenuDelete.IsEnabled = main.CanDelete;
        var photo = main.HasFile && mode == ChromeMode.Photo ? Visibility.Visible : Visibility.Collapsed;
        MenuCopyPicture.Visibility = MenuSaveRotation.Visibility = MenuSlideshow.Visibility = MenuWallpaper.Visibility = photo;
        MenuInfo.Visibility = main.HasFile ? BtnInfo.Visibility : Visibility.Collapsed;
        var video = main.VideoShown ? Visibility.Visible : Visibility.Collapsed;
        MenuScreenshot.Visibility = MenuRotateVideo.Visibility = MenuPip.Visibility = video;
        MenuLoop.Visibility = App.Settings.Current.AbLoop ? video : Visibility.Collapsed;
        MenuAspect.Visibility = App.Settings.Current.AspectRatio ? video : Visibility.Collapsed;
        if (main.VideoShown) MenuCopyPicture.Visibility = Visibility.Visible;
        MenuPhotoSeparator.Visibility = photo == Visibility.Visible ? photo : video;
        MenuCopyPicture.Header = main.VideoShown ? "Copy frame" : "Copy image";
        MenuLoop.Header = Media.LoopFrom == null ? "A-B loop: set start" : Media.LoopTo == null ? "A-B loop: set end" : "Clear A-B loop";
        MenuPip.Header = main.InPip ? "Leave picture in picture" : "Picture in picture";
        MenuOnTop.IsChecked = main.Pinned;
        FillAspectMenu();
        MenuFullscreen.Visibility = main.HasFile || main.IsFullscreen ? Visibility.Visible : Visibility.Collapsed;
        MenuSaveRotation.IsEnabled = main.CanSaveRotation;
        MenuFullscreen.Header = main.IsFullscreen ? "Exit full screen" : "Full screen";
        MenuSlideshow.Header = main.InSlideshow ? "Stop slideshow" : "Slideshow";
        MenuInfo.Header = main.InfoShown ? "Hide info" : "Info";

        foreach (var item in recentItems) Menu.Items.Remove(item);
        recentItems.Clear();
        var recent = main.RecentFolders(MenuRecentCount);
        MenuRecentSeparator.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (recent.Count == 0) return;

        recentItems.Add(new MenuItem { Header = "Recent", Style = (Style)FindResource("MenuCaption") });
        foreach (var entry in recent)
        {
            var item = new MenuItem
            {
                Header = FolderName(entry.Folder),
                InputGestureText = Path.GetFileName(entry.LastFile ?? ""),
                ToolTip = entry.Folder,
            };
            item.Click += (_, _) => main.OpenRecent(entry);
            recentItems.Add(item);
        }
        var clear = new MenuItem { Header = "Clear recent" };
        clear.Click += (_, _) => main.ClearRecent();
        recentItems.Add(clear);

        var at = Menu.Items.IndexOf(MenuRecentSeparator) + 1;
        foreach (var item in recentItems) Menu.Items.Insert(at++, item);
    }

    private static string FolderName(string folder) => Path.GetFileName(folder) is { Length: > 0 } name ? name : folder;

    internal void ShowToast(string text) => ToastHost.Show(text);

    internal void SetPinned(bool pinned) => ShowPin(BtnPin, pinned);

    internal static void ShowPin(Controls.IconButton button, bool pinned)
    {
        button.IsActive = pinned;
        button.Icon = (Geometry)button.FindResource(pinned ? "Icon.Pinned" : "Icon.Pin");
        button.IconFill = pinned ? (Brush)button.FindResource("Brush.Accent") : null;
        button.ToolTip = pinned ? "Unpin" : "Pin on top";
    }

    private MissingCodec? shownMissing;

    internal void ShowMissingCodec(MissingCodec? missing)
    {
        CodecView.Visibility = missing != null ? Visibility.Visible : Visibility.Collapsed;
        // the retry on activation comes mid-click, a rebuilt button would never get the click
        if (missing != null && shownMissing != null && missing.Format == shownMissing.Format
            && missing.Extensions.SequenceEqual(shownMissing.Extensions)) return;
        shownMissing = missing;
        CodecLinks.Children.Clear();
        if (missing == null) return;
        var names = string.Join(" and ", missing.Extensions.Select(e => e.Name));
        CodecTitle.Text = $"Windows can't open {missing.Format} photos yet";
        CodecDetail.Text = $"It needs {names} from Microsoft Store. The photo opens here once {(missing.Extensions.Count > 1 ? "they are" : "it is")} installed.";
        foreach (var extension in missing.Extensions)
        {
            var button = new Button { Style = (Style)FindResource("TextButton"), Content = $"Get {extension.Name}", Focusable = false, HorizontalAlignment = HorizontalAlignment.Center };
            button.Click += (_, _) => OpenStore(extension);
            CodecLinks.Children.Add(button);
        }
    }

    internal void ShowCameraPreview(MissingCodec? missing)
    {
        BtnCameraPreview.Visibility = missing != null ? Visibility.Visible : Visibility.Collapsed;
        if (missing == null) return;
        var extension = missing.Extensions[0];
        BtnCameraPreview.Tag = extension;
        BtnCameraPreview.Content = $"Camera preview · Get {extension.Name} for the full photo";
    }

    private void OpenStore(StoreExtension extension)
    {
        try
        {
            Process.Start(new ProcessStartInfo(extension.Link) { UseShellExecute = true });
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            ShowToast("Microsoft Store didn't open");
        }
    }

    internal void SetFullscreen(bool on)
    {
        var icon = (Geometry)FindResource(on ? "Icon.FullscreenExit" : "Icon.Fullscreen");
        var tip = ShortcutExtension.Text(on ? Command.ExitFullscreen : Command.Fullscreen, on ? "Exit full screen" : "Full screen");
        BtnFullscreenPhoto.Icon = BtnFullscreenVideo.Icon = icon;
        BtnFullscreenPhoto.ToolTip = BtnFullscreenVideo.ToolTip = tip;
        OnMainStateChanged();
    }

    // any file, but the mini player and picture in picture are too small for its panel
    private void UpdateInfoButton()
    {
        var shown = mode != ChromeMode.Empty && !miniLayout && !pipLayout && !previewLayout;
        BtnInfo.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        // the title follows the button closely, as it follows the window's edge
        TitleBlock.Margin = new Thickness(shown ? 4 : 20, 0, 16, 0);
    }

    // null title hides the panel
    internal void ShowInfo(string? title, IReadOnlyList<(string Label, string Value)> rows)
    {
        BtnInfo.IsActive = title != null;
        InfoPanel.Visibility = title != null ? Visibility.Visible : Visibility.Collapsed;
        // a RAW's preview note moves aside for the panel
        BtnCameraPreview.Margin = new Thickness(title != null ? InfoPanel.Margin.Left + InfoPanel.Width + 12 : 12, 38, 0, 0);
        if (title == null) return;
        InfoTitle.Text = title;
        InfoTitle.ToolTip = title;
        InfoRows.Children.Clear();
        foreach (var (label, value) in rows)
        {
            InfoRows.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 10, 0, 0), FontSize = 12, Foreground = (Brush)FindResource("Brush.TextSecondary") });
            InfoRows.Children.Add(new TextBlock { Text = value, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
        }
    }

    internal void Dim(bool dim) => DimLayer.Visibility = dim ? Visibility.Visible : Visibility.Collapsed;

    // a shortcut counts as activity, like a mouse move
    internal void Poke() => ShowChrome();

    private FolderDrawer? hostedDrawer;

    // the drawer floats: this far from the right edge and from the bars, below the window buttons
    private const double DrawerGap = 20;
    private const double DrawerTop = 48;
    private const double DrawerShowMs = 200;
    private const double DrawerHideMs = 160;
    // the cursor this close to the right edge, and held there, brings the closed side panel out
    private const double PeekEdge = 32;
    private const double PeekSlack = 40;

    // over the right of the picture, from the top down to the bars; the picture keeps its size
    internal void HostDrawer(FolderDrawer drawer)
    {
        hostedDrawer = drawer;
        drawer.HorizontalAlignment = HorizontalAlignment.Right;
        // the overlay takes no keyboard focus, and a ListBox item selects only once focused
        drawer.List.PreviewMouseLeftButtonDown += OnListMouseDown;
        Root.Children.Insert(Root.Children.IndexOf(Chrome) + 1, drawer);
        drawerShown = null;
        UpdateDrawer(animate: false);
        // a right click off the list is no player menu
        Root.ContextMenuOpening += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && drawer.IsAncestorOf(source) && !drawer.List.IsAncestorOf(source)) e.Handled = true;
        };
        PlaceDrawer();
    }

    private bool OverDrawer => hostedDrawer is { IsVisible: true, IsMouseOver: true };

    private void PlaceDrawer()
    {
        if (hostedDrawer == null) return;
        static double Above(FrameworkElement bar) => bar.IsVisible ? bar.ActualHeight + bar.Margin.Bottom : 0;
        var bottom = mode switch
        {
            ChromeMode.Video => Above(VideoBar),
            ChromeMode.Photo => Math.Max(Above(PhotoBar), Above(FilmPanel)),
            _ => 0,
        };
        var margin = new Thickness(0, DrawerTop, DrawerGap, bottom + DrawerGap);
        if (hostedDrawer.Margin != margin) hostedDrawer.Margin = margin;
    }

    // filmFolds: a photo folder, where the arrow folds the thumbnails away and back
    // active: the side panel is open, or would be in this mode
    internal void SetPanel(bool film, bool filmFolds, bool drawer, bool active)
    {
        if (film != filmOpen) FoldFilm(film, animate: IsVisible && FilmPanel.IsVisible);
        FilmPanel.Visibility = filmFolds ? Visibility.Visible : Visibility.Collapsed;
        BtnFilm.Icon = (Geometry)FindResource(film ? "Icon.ChevronDown" : "Icon.ChevronUp");
        BtnFilm.ToolTip = ShortcutExtension.Text(Command.TogglePanel, film ? "Hide thumbnails" : "Show thumbnails");
        // what sits at the right moves left of the drawer
        var right = drawer ? FolderDrawer.DrawerWidth + DrawerGap : 0;
        ZoomMap.Margin = new Thickness(0, 80, 16 + right, 0);
        PlaceDrawer();
        BtnPanelVideo.IsActive = BtnPanelPhoto.IsActive = active;
        Sync();
    }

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

    internal void Cloak(bool cloak)
    {
        prewarmCloaked = cloak;
        Dwmapi.Cloak(new WindowInteropHelper(this).EnsureHandle(), cloak);
    }

    // a separate window can't ride the DWM animation, so it sits it out
    internal void HoldForAnimation(bool minimized)
    {
        if (hwnd == 0) return;
        settle.Stop();
        Dwmapi.Cloak(hwnd, true);
        if (!minimized) settle.Start();
    }

    private void Settle()
    {
        settle.Stop();
        if (prewarmCloaked) return;
        Sync();
        Dwmapi.Cloak(hwnd, false);
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
    }

    internal void Sync()
    {
        if (hwnd == 0 || main.Hwnd == 0 || User32.IsIconic(main.Hwnd)) return;
        var r = main.OverlayRect();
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
        UpdateMedia();
        LiftSubtitles();
        Chrome.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
        UpdateDrawer();
    }

    private void HideChrome()
    {
        idle.Stop();
        // a paused video keeps its controls, as a stopped player would; a song's card never fades
        if (audioLayout || !chromeShown || Menu.IsOpen || openMenus > 0 || IsOverControls() || hostedDrawer is { IsFiltering: true }
            || (mode == ChromeMode.Video && main.MediaHost.Paused)) return;
        chromeShown = false;
        if (main.Peeking) main.Peek(false);
        LiftSubtitles();
        Chrome.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        UpdateDrawer();
        if ((mode == ChromeMode.Video || main.IsFullscreen) && Root.IsMouseOver) Root.Cursor = Cursors.None;
    }

    private bool? drawerShown;

    // open and with the controls, the side panel slides in from the right as it fades in, and out the same way;
    // a hidden one lets the mouse through, so the first move brings it back
    internal void UpdateDrawer(bool animate = true)
    {
        if (hostedDrawer is not { } drawer) return;
        LayoutAudio();
        var shown = drawer.IsOpen && chromeShown;
        if (shown == drawerShown)
        {
            if (!drawer.IsOpen && drawer.Opacity == 0) drawer.Visibility = Visibility.Collapsed;
            return;
        }
        drawerShown = shown;
        drawer.IsHitTestVisible = shown;
        if (drawer.IsOpen) drawer.Visibility = Visibility.Visible;
        if (drawer.RenderTransform is not TranslateTransform slide) drawer.RenderTransform = slide = new TranslateTransform();
        var duration = TimeSpan.FromMilliseconds(!animate || !IsVisible ? 0 : shown ? DrawerShowMs : DrawerHideMs);
        // the fade runs evenly over the whole slide, or it is over before the eye sees it;
        // in, the panel lands early and settles while it fades in; out, it fades in place, then speeds away
        var fade = new DoubleAnimation(shown ? 1 : 0, duration);
        fade.Completed += (_, _) =>
        {
            if (drawerShown == false && !drawer.IsOpen) drawer.Visibility = Visibility.Collapsed;
        };
        drawer.BeginAnimation(OpacityProperty, fade);
        var ease = new CubicEase { EasingMode = shown ? EasingMode.EaseOut : EasingMode.EaseIn };
        slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(shown ? 0 : FolderDrawer.DrawerWidth + DrawerGap, duration) { EasingFunction = ease });
    }

    private static void Restart(DispatcherTimer timer, double ms)
    {
        timer.Stop();
        timer.Interval = TimeSpan.FromMilliseconds(ms);
        timer.Start();
    }

    // below the window buttons and above the bars, so a close or a seek never brings it out
    private bool AtPeekEdge(Point p) => p.X >= Root.ActualWidth - PeekEdge && p.Y >= DrawerTop && !OverBars(p);

    private bool PeekBusy => Menu.IsOpen || openMenus > 0 || hostedDrawer is { IsFiltering: true } || hostedDrawer?.List.ContextMenu is { IsOpen: true }
        || Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed;

    private void TrackPeek(Point p)
    {
        if (!AtPeekEdge(p)) peekIn.Stop();
        // on the screen's edge the cursor stops at once; a window's edge it may just be passing on the way to resize
        else if (!peekIn.IsEnabled && main.CanPeek) Restart(peekIn, main.WindowState == WindowState.Maximized || main.IsFullscreen ? 120 : 250);
        if (!main.Peeking) return;
        if (p.X < Root.ActualWidth - FolderDrawer.DrawerWidth - DrawerGap - PeekSlack)
        {
            if (!peekOut.IsEnabled) Restart(peekOut, 300);
        }
        else
        {
            peekOut.Stop();
        }
    }

    private void PeekIn()
    {
        peekIn.Stop();
        if (Root.IsMouseOver && AtPeekEdge(lastMouse) && !PeekBusy && main.CanPeek) main.Peek(true);
    }

    private void PeekOut()
    {
        peekOut.Stop();
        if (PeekBusy || OverDrawer) return;
        if (Root.IsMouseOver && lastMouse.X >= Root.ActualWidth - FolderDrawer.DrawerWidth - DrawerGap - PeekSlack) return;
        main.Peek(false);
    }

    // the strip of the bottom bars, the gaps between their buttons too
    private bool OverBars(Point p)
    {
        static double Above(FrameworkElement bar) => bar.IsVisible ? bar.ActualHeight + bar.Margin.Bottom : 0;
        var bottom = Math.Max(Above(VideoBar), Math.Max(Above(PhotoBar), Above(FilmPanel)));
        return p.Y >= Root.ActualHeight - bottom;
    }

    private bool IsOverControls() => OverDrawer || TopBar.IsMouseOver || BtnInfo.IsMouseOver || BtnCameraPreview.IsMouseOver || PhotoBar.IsMouseOver || BtnFilm.IsMouseOver || VideoBar.IsMouseOver || Film.IsMouseOver || InfoPanel.IsMouseOver;

    private void ToggleMaximize() => main.ToggleMaximize();

    // full screen counts as maximized: the button leaves it
    private void OnMainStateChanged()
    {
        var maximized = main.WindowState == WindowState.Maximized || main.IsFullscreen;
        BtnMax.Icon = (Geometry)FindResource(maximized ? "Icon.Restore" : "Icon.Maximize");
        BtnMax.ToolTip = maximized ? "Restore" : "Maximize";
        UpdateClip();
    }

    // DWM rounds the main window, the overlay has to follow
    private void UpdateClip()
    {
        Root.Clip = main.WindowState == WindowState.Maximized || main.IsFullscreen
            ? null
            : new RectangleGeometry(new Rect(Root.RenderSize), CornerRadius, CornerRadius);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Root);
        if (press is { } from && e.LeftButton == MouseButtonState.Pressed && Drag(from, p)) return;
        if (p == lastMouse) return;
        lastMouse = p;
        ShowChrome();
        TrackPeek(p);
        Root.Cursor = EdgeAt(p) switch
        {
            1 or 2 => Cursors.SizeWE,
            3 or 6 => Cursors.SizeNS,
            4 or 8 => Cursors.SizeNWSE,
            5 or 7 => Cursors.SizeNESW,
            _ => null,
        };
        // the edge wins over the window buttons, as in Windows
        Root.ForceCursor = Root.Cursor != null;
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var edge = EdgeAt(e.GetPosition(Root));
        if (edge == 0) return;
        User32.ReleaseCapture();
        User32.SendMessage(main.Hwnd, User32.WM_SYSCOMMAND, User32.SC_SIZE + edge, 0);
        e.Handled = true;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (OverDrawer) return;
        // a click on the content only closes the side panel, as its cross does; a double click goes on as before
        if (e.ClickCount == 1 && e.GetPosition(Root).Y >= CaptionHeight && hostedDrawer is { IsOpen: true }
            && !IsOverControls() && !OverBars(e.GetPosition(Root)))
        {
            main.CloseSidebar();
            e.Handled = true;
            return;
        }
        if (e.GetPosition(Root).Y >= CaptionHeight)
        {
            if (e.ClickCount == 2)
            {
                main.HandleGesture(new Gesture(Gesture.DoubleClick, MainWindow.CurrentMods));
            }
            else
            {
                press = e.GetPosition(Root);
                Root.CaptureMouse();
            }
        }
        else if (main.IsFullscreen)
        {
            // nothing to move or maximize, a double click leaves like on the picture
            if (e.ClickCount == 2) main.ToggleFullscreen();
        }
        else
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

    // a press that barely moves stays a click; a zoomed photo pans, anything else moves the window
    private bool Drag(Point from, Point to)
    {
        if (!panning && (to - from).Length < DragThreshold) return true;
        if (!panning && !main.CanPan)
        {
            EndPress();
            if (main.IsFullscreen) return true;
            User32.ReleaseCapture();
            User32.SendMessage(main.Hwnd, User32.WM_SYSCOMMAND, User32.SC_DRAGMOVE, 0);
            return true;
        }
        if (!panning)
        {
            panning = true;
            Root.Cursor = Cursors.SizeAll;
        }
        main.PanBy(to - from);
        press = to;
        return true;
    }

    private void EndPress()
    {
        press = null;
        if (panning)
        {
            panning = false;
            Root.Cursor = null;
        }
        if (Root.IsMouseCaptured) Root.ReleaseMouseCapture();
    }

    // WMSZ_* codes for SC_SIZE; corners reach a bit along each side
    private int EdgeAt(Point p)
    {
        // the mini player keeps its size
        if (main.WindowState == WindowState.Maximized || main.IsFullscreen || miniLayout) return 0;
        double w = Root.ActualWidth, h = Root.ActualHeight;
        bool l = p.X < Edge, r = p.X > w - Edge, t = p.Y < Edge, b = p.Y > h - Edge;
        bool lc = p.X < Corner, rc = p.X > w - Corner, tc = p.Y < Corner, bc = p.Y > h - Corner;
        if ((t && lc) || (l && tc)) return 4;
        if ((t && rc) || (r && tc)) return 5;
        if ((b && lc) || (l && bc)) return 7;
        if ((b && rc) || (r && bc)) return 8;
        if (l) return 1;
        if (r) return 2;
        if (t) return 3;
        return b ? 6 : 0;
    }
    // ListBox would focus the item and pull the keyboard away from the main window
    private void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        var list = (ListBox)sender;
        if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is not ListBoxItem item) return;
        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            item.IsSelected = !item.IsSelected;
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && list.SelectedIndex >= 0)
        {
            int from = list.SelectedIndex, to = list.ItemContainerGenerator.IndexFromContainer(item);
            for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++) list.SelectedItems.Add(list.Items[i]);
        }
        else
        {
            list.SelectedItem = item.DataContext;
        }
    }

    private (bool Left, bool Right, double Width) filmFade;
    private bool filmOpen;
    private readonly ScaleTransform filmFold = new(1, 1);

    // the strip folds down into the arrow and opens up from it
    private void FoldFilm(bool open, bool animate)
    {
        filmOpen = open;
        Film.LayoutTransform = filmFold;
        if (!animate)
        {
            filmFold.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            Film.BeginAnimation(OpacityProperty, null);
            filmFold.ScaleY = 1;
            Film.Opacity = 1;
            Film.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        double from = 1;
        if (open && Film.Visibility != Visibility.Visible)
        {
            from = 0;
            Film.Visibility = Visibility.Visible;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(FoldMs);
        var fold = open
            ? new DoubleAnimation(from == 0 ? 0 : filmFold.ScaleY, 1, duration) { EasingFunction = ease }
            : new DoubleAnimation(0, duration) { EasingFunction = ease };
        if (!open) fold.Completed += (_, _) => { if (!filmOpen) Film.Visibility = Visibility.Collapsed; };
        filmFold.BeginAnimation(ScaleTransform.ScaleYProperty, fold);
        Film.BeginAnimation(OpacityProperty, open
            ? new DoubleAnimation(from == 0 ? 0 : Film.Opacity, 1, duration)
            : new DoubleAnimation(0, duration));
    }

    private void OnFilmScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportWidthChange != 0 && e.ViewportWidth > 0) FilmBinder.Recenter();
        UpdateFilmFade();
    }

    private void UpdateFilmFade()
    {
        if (VisualTreeHelper.GetChildrenCount(Film) == 0 || VisualTreeHelper.GetChild(Film, 0) is not ScrollViewer viewer) return;
        var left = viewer.HorizontalOffset > 0.5;
        var right = viewer.HorizontalOffset + viewer.ViewportWidth < viewer.ExtentWidth - 0.5;
        var fade = (left, right, Film.ActualWidth);
        if (fade == filmFade) return;
        filmFade = fade;
        if ((!left && !right) || Film.ActualWidth <= 0)
        {
            Film.OpacityMask = null;
            return;
        }
        var edge = Math.Min(0.3, FilmFade / Film.ActualWidth);
        var mask = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        mask.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
        mask.GradientStops.Add(new GradientStop(Colors.Black, edge));
        mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - edge));
        mask.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
        mask.Freeze();
        Film.OpacityMask = mask;
    }

    private void OnFilmWheel(object sender, MouseWheelEventArgs e)
    {
        if (VisualTreeHelper.GetChildrenCount(Film) == 0 || VisualTreeHelper.GetChild(Film, 0) is not ScrollViewer viewer) return;
        FilmBinder.StopSlide();
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - e.Delta / 120.0 * FilmItemWidth * 3);
        e.Handled = true;
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => main.OpenSettings();

    private void OnAboutClick(object sender, RoutedEventArgs e) => main.OpenAbout();

    private void OnExitClick(object sender, RoutedEventArgs e) => main.Exit();
}
