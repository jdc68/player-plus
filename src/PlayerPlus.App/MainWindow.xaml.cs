using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PlayerPlus.App.Views;
using PlayerPlus.Interop;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.App;

public partial class MainWindow : Window
{
    private ChromeWindow? chrome;
    private ChromeState state = new(ChromeMode.Empty, "Player+", "", 0, 0);
    private WindowState shownState;
    private bool placed;
    private bool prewarming;
    private bool exiting;
    private nint focusBeforePrewarm;
    private FolderModel? folder;
    private FolderDrawer? drawer;
    private string? currentPath;
    // until settings.json (1.8) it lasts for the session
    private bool panelShown = true;
    private bool syncQueued;
    private bool openFirstFile;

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

        if (files.Count > 0 && Directory.Exists(files[0]))
            ShowFolder(files[0]);
        else if (files.Count > 0)
            ShowFile(files[0], fromPanel: false);

        if (prewarming) EndPrewarm();
        if (!placed) Center();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Activate();
        PerfLog.Shown(request);
    }

    internal void TogglePanel()
    {
        panelShown = !panelShown;
        SyncPanels();
    }

    // the overlay stays off the drawer, which lives in this window
    internal User32.RECT OverlayRect()
    {
        var r = User32.ClientScreenRect(Hwnd);
        if (drawer is not { Visibility: Visibility.Visible }) return r;
        var width = (int)Math.Round(FolderDrawer.DrawerWidth * VisualTreeHelper.GetDpi(this).DpiScaleX);
        return r with { Right = r.Right - width };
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
        chrome.FilmBinder.Activated += e => ShowFile(e.Path, fromPanel: true);
        SyncPanels();
        if (prewarming)
        {
            chrome.Cloak(true);
            PrewarmPanels();
            chrome.ContentRendered += HideAfterPrewarm;
        }
        if (IsVisible) chrome.Follow(true);
    }

    private void ShowFile(string path, bool fromPanel)
    {
        currentPath = path;
        openFirstFile = false;
        OpenFolder(path, fromPanel);
        ShowContent(path);
        SyncPanels();
    }

    private void ShowContent(string path)
    {
        Title = $"{Path.GetFileName(path)} — Player+";
        // anything that isn't a photo is left to mpv
        var mode = MediaFormats.KindOf(path) == MediaKind.Photo ? ChromeMode.Photo : ChromeMode.Video;
        EmptyHint.Visibility = Visibility.Collapsed;
        ImageHost.Visibility = mode == ChromeMode.Photo ? Visibility.Visible : Visibility.Collapsed;
        MediaHost.Visibility = mode == ChromeMode.Video ? Visibility.Visible : Visibility.Collapsed;

        if (chrome != null && state.Mode != ChromeMode.Empty && state.Mode != mode)
            chrome.ShowToast(mode == ChromeMode.Photo ? "Photo view" : "Media view");
        state = new ChromeState(mode, Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", 0, 0);
    }

    // the kind chip follows the opened file, a step inside the panel keeps it
    private void OpenFolder(string path, bool fromPanel)
    {
        var kind = MediaFormats.KindOf(path);
        MediaKind? filter = MediaFormats.IsPlayable(kind) ? kind : null;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder != null && string.Equals(folder.Folder, dir, StringComparison.OrdinalIgnoreCase))
        {
            if (!fromPanel) folder.Filter = filter;
            return;
        }

        if (fromPanel && folder != null) filter = folder.Filter;
        ReplaceFolder(dir, filter);
    }

    // a folder opens on its first media file in Explorer order, once the whole list is read
    private void ShowFolder(string dir)
    {
        currentPath = null;
        openFirstFile = true;
        dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        Title = $"{Path.GetFileName(dir)} — Player+";
        EmptyHint.Visibility = Visibility.Collapsed;
        ImageHost.Visibility = Visibility.Collapsed;
        MediaHost.Visibility = Visibility.Collapsed;
        state = new ChromeState(ChromeMode.Empty, Path.GetFileName(dir) is { Length: > 0 } name ? name : dir,
            Path.GetDirectoryName(dir) ?? "", 0, 0);
        ReplaceFolder(dir, null);
        SyncPanels();
    }

    private void ReplaceFolder(string? dir, MediaKind? filter)
    {
        folder?.Dispose();
        folder = null;
        if (dir == null) return;

        var model = new FolderModel(dir, context: SynchronizationContext.Current) { Filter = filter };
        // batches arrive at Normal priority, ahead of rendering; one sync after the frame is enough
        model.Changed += (_, _) =>
        {
            if (model != folder || syncQueued) return;
            syncQueued = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                syncQueued = false;
                if (model != folder) return;
                if (openFirstFile && model.IsLoaded)
                    OpenFirstFile(model);
                else
                    SyncPanels();
            });
        };
        folder = model;
        // the file goes on screen first, the folder after it
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => LoadFolder(model));
    }

    private void OpenFirstFile(FolderModel model)
    {
        openFirstFile = false;
        if (MediaFolder.FirstToOpen(model.Items) is { } first)
        {
            model.Filter = first.Kind;
            ShowFile(first.Path, fromPanel: true);
            return;
        }
        EmptyHint.Text = "No photos, videos or music in this folder";
        EmptyHint.Visibility = Visibility.Visible;
    }

    private static async void LoadFolder(FolderModel model)
    {
        try
        {
            await model.LoadAsync();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            // gone or locked folder: the file still shows, the panel stays empty
        }
    }

    private void SyncPanels()
    {
        if (folder is { } f && currentPath != null)
            state = state with { Position = f.IndexOf(currentPath) + 1, Count = f.Items.Count };
        chrome?.Apply(state);

        var showDrawer = panelShown && folder != null && state.Mode == ChromeMode.Video;
        if (showDrawer) EnsureDrawer();
        if (drawer != null)
        {
            drawer.Visibility = showDrawer ? Visibility.Visible : Visibility.Collapsed;
            if (showDrawer)
            {
                drawer.Show(folder!);
                drawer.Binder.SetCurrent(currentPath!);
            }
        }

        if (chrome == null) return;
        var showFilm = panelShown && folder != null && state.Mode == ChromeMode.Photo;
        chrome.SetPanel(showFilm, showDrawer, panelShown);
        if (showFilm)
        {
            chrome.FilmBinder.SetItems(folder!.Items);
            chrome.FilmBinder.SetCurrent(currentPath!);
        }
    }

    private FolderDrawer EnsureDrawer()
    {
        if (drawer != null) return drawer;
        drawer = new FolderDrawer(this);
        Grid.SetColumn(drawer, 1);
        Layout.Children.Add(drawer);
        drawer.Binder.Activated += e => ShowFile(e.Path, fromPanel: true);
        return drawer;
    }

    // the first panel build costs 15-30 ms of JIT and templates; the prewarm pays it hidden
    private static readonly FolderEntry[] PrewarmEntries =
        [new(@"C:\prewarm.jpg", MediaKind.Photo), new(@"C:\prewarm.mp4", MediaKind.Video)];

    private void PrewarmPanels()
    {
        EnsureDrawer().Visibility = Visibility.Visible;
        drawer!.Binder.SetItems(PrewarmEntries);
        if (chrome == null) return;
        chrome.SetPanel(film: true, drawer: true, active: true);
        chrome.FilmBinder.SetItems(PrewarmEntries);
    }

    private void Step(int step)
    {
        if (folder is not { Items: { Count: > 0 } items } || currentPath == null) return;
        var i = folder.IndexOf(currentPath);
        var next = i < 0 ? (step > 0 ? 0 : items.Count - 1) : i + step;
        if (next >= 0 && next < items.Count) ShowFile(items[next].Path, fromPanel: true);
    }

    private async void StepFolder(int step)
    {
        if (folder == null) return;
        var filter = folder.Filter;
        var from = folder.Folder;
        var first = await Task.Run(() => FirstFileNextTo(from, step, filter));
        if (first != null && folder?.Folder == from) ShowFile(first, fromPanel: true);
    }

    private static string? FirstFileNextTo(string folder, int step, MediaKind? filter)
    {
        if (MediaFolder.Sibling(folder, step) is not { } next) return null;
        var files = MediaFolder.Scan(next).ToList();
        var pick = files.Where(e => filter == null || e.Kind == filter).Select(e => e.Path).ToList();
        if (pick.Count == 0) pick = files.Select(e => e.Path).ToList();
        pick.Sort(MediaFolder.NameOrder);
        return pick.FirstOrDefault();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Tab:
                TogglePanel();
                e.Handled = true;
                break;
            case Key.PageDown or Key.PageUp:
                var step = e.Key == Key.PageDown ? 1 : -1;
                if (Keyboard.Modifiers == ModifierKeys.Control)
                    StepFolder(step);
                else
                    Step(step);
                e.Handled = true;
                break;
        }
        if (e.Handled) chrome?.Poke();
        base.OnPreviewKeyDown(e);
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
        PrewarmPanels();
    }

    private void HideAfterPrewarm(object? sender, EventArgs e)
    {
        chrome!.ContentRendered -= HideAfterPrewarm;
        if (!prewarming) return;
        Hide();
        EndPrewarm();
        SyncPanels();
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
