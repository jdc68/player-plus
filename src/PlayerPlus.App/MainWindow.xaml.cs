using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PlayerPlus.App.Views;
using PlayerPlus.Imaging;
using PlayerPlus.Media;
using PlayerPlus.Interop;
using PlayerPlus.Core.Diagnostics;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Input;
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
    private (MissingCodec? Missing, MissingCodec? Camera) codecHints;
    private FolderDrawer? drawer;
    private string? currentPath;
    private SettingsWindow? settingsWindow;
    private Window? modal;
    private bool syncQueued;
    private bool openFirstFile;
    private readonly PhotoLoader photos;
    private long photoClock;
    private long switchStarted;
    private int lastStep = 1;

    public MainWindow()
    {
        InitializeComponent();
        AcceptDrops(this);
        photos = new PhotoLoader(Dispatcher, App.Settings.Current.PhotoCacheBytes);
        photos.Loaded += OnPhoto;
        photos.Failed += OnPhotoFailed;
        MediaHost.Failed += OnMediaFailed;
        MediaHost.Playing += OnMediaPlaying;
        WirePlayback();
        WireAudio();
        WireInfo();
        WireSession();
        Activated += (_, _) => RetryMissingCodec();
        WireZoom();
        IsVisibleChanged += (_, _) =>
        {
            chrome?.Follow(IsVisible);
            UpdateSession();
            if (IsVisible) return;
            // a hidden player keeps no decoded photos
            ClearPhoto();
            MediaHost.Stop();
            StopSlideshow();
            LeaveFullscreen();
        };
        StateChanged += (_, _) => OnStateForFullscreen();
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, CreateChrome);
    }

    internal nint Hwnd { get; private set; }

    internal void Open(OpenRequest request)
    {
        // a file opened from Explorer or --exit wins over an open dialog
        modal?.Close();
        if (request.HasFlag(OpenRequest.ExitFlag))
        {
            Exit();
            return;
        }
        // checks by hand that a crash leaves its log
        if (request.HasFlag(OpenRequest.CrashTestFlag)) throw new InvalidOperationException("Crash test (--crash-test)");

        ClosePreview(notify: true);
        var files = request.Files;
        photoClock = request.ClientStartedAt;
        if (files.Count == 0 && request.HasFlag(OpenRequest.BackgroundFlag))
        {
            // once shown or warmed there is nothing left to warm
            if (!placed) Prewarm();
            return;
        }

        if (files.Count > 0 && Directory.Exists(files[0]))
            ShowFolder(files[0], request.HasFlag(OpenRequest.SubfoldersFlag));
        else if (files.Count > 0)
            ShowPicked(files[0]);
        Surface(request);
    }

    private void Surface(OpenRequest request)
    {
        if (prewarming) EndPrewarm();
        if (!placed) Center();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        TakeKeyboard();
        PerfLog.Shown(request);
    }

    // a window hidden while active stays active for its thread, Activate alone would leave it without the keys
    internal void TakeKeyboard()
    {
        Activate();
        if (User32.GetFocus() == 0) User32.SetFocus(Hwnd);
    }

    internal void CopyFiles()
    {
        var targets = Targets();
        if (targets.Count == 0) return;
        chrome?.ShowToast(!FileActions.Copy(targets) ? "Clipboard is busy, try again"
            : targets.Count == 1 ? "Copied" : $"Copied {targets.Count} files");
    }

    // pixels; a bigger copy takes long enough to say so
    private const long LargePicture = 4_000_000;
    private bool copyingPicture;

    // the photo's own pixels at full size, turned as on screen
    internal async void CopyPicture()
    {
        if (state.Mode == ChromeMode.Video)
        {
            CopyFrame();
            return;
        }
        if (copyingPicture || ShownPhoto is not { } shown) return;
        copyingPicture = true;
        var clock = Stopwatch.StartNew();
        if ((long)shown.Width * shown.Height > LargePicture) chrome?.ShowToast("Copying…");
        try
        {
            var picture = await Task.Run(() => PictureClipboard.Prepare(shown.Path, shown.Orientation, cameraPreview: shown.Missing != null));
            var put = PictureClipboard.Put(picture);
            PerfLog.PictureCopied(shown.Path, picture.Width, picture.Height, picture.Png != null, clock.Elapsed.TotalMilliseconds);
            chrome?.ShowToast(put ? "Image copied" : "Clipboard is busy, try again");
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidDataException or OutOfMemoryException)
        {
            chrome?.ShowToast("Can't copy this image");
        }
        finally
        {
            copyingPicture = false;
            // a 24 MP copy holds ~200 MB until collected
            PhotoLoader.Release();
        }
    }

    internal void ShowInFolder() => FileActions.ShowInFolder(Targets());

    internal void DeleteFiles()
    {
        var targets = Targets();
        if (targets.Count == 0) return;
        if (!ShellFiles.HasRecycleBin(targets[0]))
        {
            chrome?.ShowToast(NoRecycleBin);
            return;
        }
        var heading = targets.Count == 1 ? "Move to the Recycle Bin?" : $"Move {targets.Count} files to the Recycle Bin?";
        var detail = targets.Count == 1 ? Path.GetFileName(targets[0]) : "";
        if (!ShowModal(ConfirmDialog.Create(heading, detail, "Delete"))) return;

        // the next file goes on screen first, so the engine lets go of this one
        if (currentPath != null && targets.Contains(currentPath, StringComparer.OrdinalIgnoreCase))
        {
            if (MediaHost.Path != null) MediaHost.Release();
            MoveOff(targets);
        }
        bool done;
        var recycled = new List<(string Path, string? Bin)>();
        try
        {
            done = ShellFiles.Recycle(Hwnd, targets, recycled);
        }
        catch (COMException)
        {
            done = false;
        }
        if (folder is { IsList: true } list) list.Forget(recycled.Select(r => r.Path));
        ReportDeleted(recycled);
        chrome?.ShowToast(!done ? "Not deleted"
            : targets.Count == 1 ? "Moved to the Recycle Bin" : $"Moved {targets.Count} files to the Recycle Bin");
    }

    // the thumbnails stay with Tab, the button beside them opens the side panel
    internal void TogglePhotoSidebar()
    {
        peek = false;
        App.Settings.Current.ShowPhotoSidebar = !App.Settings.Current.ShowPhotoSidebar;
        ApplySettings();
    }

    internal void TogglePanel()
    {
        peek = false;
        App.Settings.Current.ShowPanel = !App.Settings.Current.ShowPanel;
        settingsWindow?.Refresh();
        ApplySettings();
    }

    internal void OpenSettings()
    {
        if (modal != null || inSystemDialog) return;
        settingsWindow = new SettingsWindow(this);
        ShowModal(settingsWindow);
        settingsWindow = null;
    }

    internal void OpenAbout()
    {
        if (modal != null || inSystemDialog) return;
        ShowModal(new AboutWindow());
    }

    // About is only to read: a click anywhere on the player closes it and does nothing else
    internal bool CloseAboutOnClick(nint lParam)
    {
        if (modal is not AboutWindow about || !User32.IsBlockedClick(lParam)) return false;
        // not inside the message: the dialog's loop is still running it
        Dispatcher.BeginInvoke(about.Close);
        return true;
    }

    // the player stays dimmed and takes no input until the dialog closes
    private bool ShowModal(Window dialog)
    {
        if (modal != null || inSystemDialog) return false;
        modal = dialog;
        // owned by the overlay, a dialog stays above it; owned by this window, the overlay could cover it and take its clicks
        dialog.Owner = chrome is { IsVisible: true } ? chrome : this;
        // never taller than the player, Settings scrolls instead
        dialog.MaxHeight = Math.Max(240, dialog.Owner.ActualHeight);
        Dim(true);
        try
        {
            return dialog.ShowDialog() == true;
        }
        finally
        {
            modal = null;
            Dim(false);
            // Windows would activate the owner, the overlay, and keys would stop reaching this window
            if (IsVisible && WindowState != WindowState.Minimized) Activate();
        }
    }

    private void Dim(bool dim)
    {
        chrome?.Dim(dim);
    }

    private bool pinned;

    internal bool Pinned => pinned;

    internal void TogglePin()
    {
        pinned = !pinned;
        ApplyPin();
        chrome?.ShowToast(pinned ? "Pinned on top" : "Unpinned");
    }

    // an owned window follows its owner, the overlay stays on top with the player
    private void ApplyPin()
    {
        Topmost = pinned || InPreview;
        chrome?.SetPinned(pinned);
    }

    internal void ApplySettings()
    {
        photos.Budget = App.Settings.Current.PhotoCacheBytes;
        chrome?.UpdateSeekStep();
        // a feature turned off in Settings takes its effect away too
        var s = App.Settings.Current;
        if (!s.AbLoop && MediaHost.LoopFrom != null) MediaHost.ClearLoop();
        if (!s.AspectRatio && MediaHost.Aspect != null)
        {
            MediaHost.SetAspect(null);
            ResetVideoZoom();
        }
        SaveSettings();
        SyncPanels();
    }

    internal bool SaveSettings()
    {
        try
        {
            App.Settings.Save();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            chrome?.ShowToast("Settings not saved");
            return false;
        }
    }

    internal User32.RECT OverlayRect() => User32.ClientScreenRect(Hwnd);

    internal void Exit()
    {
        RememberMiniPlace();
        SaveRecent();
        SaveVolume();
        exiting = true;
        MediaHost.Stop();
        SavePositions(wait: true);
        MediaHost.Shutdown();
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
        RememberMiniPlace();
        SaveRecent();
        if (!exiting && InPreview)
        {
            e.Cancel = true;
            ClosePreview(notify: true);
        }
        else if (!exiting && App.Settings.Current.KeepRunning)
        {
            e.Cancel = true;
            Hide();
            pinned = false;
            ApplyPin();
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (!exiting) Application.Current.Shutdown();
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
                    if (!switchingScreen) chrome?.HoldForAnimation(now == WindowState.Minimized);
                }
                chrome?.Sync();
                break;
            // runs before the WindowChrome hook, which would take the whole window
            // full screen covers the whole monitor, the taskbar too
            case User32.WM_SETCURSOR when CloseAboutOnClick(lParam):
                handled = true;
                return 1;
            case User32.WM_APPCOMMAND when HandleAppCommand(lParam):
                handled = true;
                return 1;
            case User32.WM_NCCALCSIZE when wParam != 0 && User32.IsZoomed(hwnd) && !IsFullscreen:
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
        if (drawer != null) chrome.HostDrawer(drawer);
        if (SongShown)
        {
            chrome.SetAudio(true);
            chrome.SetMini(InMini);
            if (songTags != null) chrome.ShowSong(songTags);
            chrome.ShowCover(songCover, Path.GetDirectoryName(currentPath));
            chrome.ShowLyrics(songLyrics);
        }
        chrome.FilmBinder.Activated += e => ShowFile(e.Path, fromPanel: true);
        if (pendingToast != null) chrome.ShowToast(pendingToast);
        pendingToast = null;
        ApplyPin();
        if (InPreview) chrome.SetPreview(true);
        ShowCodecHints(codecHints.Missing, codecHints.Camera);
        SyncPanels();
        if (prewarming)
        {
            chrome.Cloak(true);
            PrewarmPanels();
            chrome.ContentRendered += HideAfterPrewarm;
        }
        if (IsVisible) chrome.Follow(true);
    }

    // a file picked anew shows its own folder, not the list Explorer+ sent before
    private void ShowPicked(string path)
    {
        if (folder is { IsList: true }) ReplaceFolder(null, null);
        ShowFile(path, fromPanel: false);
    }

    private void ShowFile(string path, bool fromPanel)
    {
        var before = folder != null && currentPath != null ? folder.IndexOf(currentPath) : -1;
        currentPath = ErrorLog.CurrentFile = path;
        openFirstFile = false;
        OpenFolder(path, fromPanel);
        RememberKind(path);
        var after = folder?.IndexOf(path) ?? -1;
        if (before >= 0 && after >= 0 && after != before) lastStep = after > before ? 1 : -1;
        ShowContent(path);
        Remember(path);
        SyncPanels();
        RestartSlideshow();
        UpdateInfo();
        UpdateSession();
        SyncPeer(path);
    }

    private void ShowContent(string path)
    {
        Title = $"{Path.GetFileName(path)} — Player+";
        // anything that isn't a photo is left to mpv
        var kind = MediaFormats.KindOf(path);
        var mode = kind == MediaKind.Photo ? ChromeMode.Photo : ChromeMode.Video;
        var song = kind == MediaKind.Audio;
        if (song) EnterAudio();
        else LeaveAudio();
        EmptyHint.Visibility = Visibility.Collapsed;
        PhotoPicture? cached = null;
        if (mode == ChromeMode.Photo)
        {
            MediaHost.Stop();
            // the last photo stays on screen until the next one is ready
            if (ImageHost.Visibility != Visibility.Visible) ImageHost.Show(null);
            // zoom belongs to one photo, its full frame goes with it
            if (ImageHost.Reset()) Dispatcher.BeginInvoke(DispatcherPriority.Background, PhotoLoader.Release);
            var (w, h) = User32.LargestMonitor();
            var started = Stopwatch.GetTimestamp();
            switchStarted = 0;
            if (photos.Show(path, PhotoNeighbors(), w, h) is { } hit)
            {
                ImageHost.Show(hit);
                cached = hit;
                HideCodecHints();
                PerfLog.Switched(started, cached: true);
                if (photoClock != 0) PerfLog.PhotoShown(photoClock, preview: false);
                photoClock = 0;
            }
            else
            {
                switchStarted = started;
            }
        }
        else
        {
            ClearPhoto();
            HideCodecHints();
            StopSlideshow();
        }
        ImageHost.Visibility = mode == ChromeMode.Photo ? Visibility.Visible : Visibility.Collapsed;
        // a song draws nothing, the overlay shows its card; hidden, not collapsed, mpv still needs the window
        MediaHost.Visibility = mode != ChromeMode.Video ? Visibility.Collapsed : song ? Visibility.Hidden : Visibility.Visible;
        if (mode == ChromeMode.Video) PlayMedia(path);
        if (song) ShowSongFile(path);
        if (cached != null) PlayAnimation(cached);

        if (chrome != null && state.Mode != ChromeMode.Empty && state.Mode != mode)
            chrome.ShowToast(mode == ChromeMode.Photo ? "Photo view" : "Media view");
        state = new ChromeState(mode, Path.GetFileName(path), Path.GetDirectoryName(path) ?? "", 0, 0);
    }

    private void OnPhoto(PhotoPicture picture)
    {
        if (!string.Equals(picture.Path, currentPath, StringComparison.OrdinalIgnoreCase)) return;
        if (picture.IsPreview && ImageHost.Picture is { IsPreview: false } shown && shown.Path == picture.Path) return;
        ImageHost.Show(picture);
        PlayAnimation(picture);
        ShowCodecHints(null, picture.Missing);
        if (!picture.IsPreview) Sharpen();
        if (infoShown) UpdateInfo();
        if (!picture.IsPreview && switchStarted != 0)
        {
            PerfLog.Switched(switchStarted, cached: false);
            switchStarted = 0;
        }
        if (photoClock == 0) return;
        PerfLog.PhotoShown(photoClock, picture.IsPreview);
        if (!picture.IsPreview) photoClock = 0;
    }

    private void OnPhotoFailed(string path, MissingCodec? missing)
    {
        if (!string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase)) return;
        ImageHost.Show(null);
        ShowCodecHints(missing, null);
        EmptyHint.Text = "Can't open this photo";
        EmptyHint.Visibility = missing == null ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool AnimationShown => state.Mode == ChromeMode.Photo && MediaHost.IsAnimation
        && string.Equals(MediaHost.Path, currentPath, StringComparison.OrdinalIgnoreCase);

    // the first frame from WIC stays on screen until mpv shows the moving one
    private void PlayAnimation(PhotoPicture picture)
    {
        if (!picture.Animated || picture.IsPreview
            || !string.Equals(picture.Path, currentPath, StringComparison.OrdinalIgnoreCase)
            || string.Equals(MediaHost.Path, picture.Path, StringComparison.OrdinalIgnoreCase)) return;
        // hidden, not collapsed: the video window must exist to play into
        MediaHost.Visibility = Visibility.Hidden;
        MediaHost.Play(picture.Path, animation: true);
    }

    private void OnMediaFailed(string path, string reason)
    {
        if (!string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase)) return;
        MediaHost.Stop();
        MediaHost.Visibility = Visibility.Collapsed;
        // an animation mpv can't play stays as its still first frame
        if (state.Mode == ChromeMode.Photo) return;
        EmptyHint.Text = MpvLibrary.IsLoaded ? "Can't play this file" : "Can't load the video engine (libmpv-2.dll)";
        EmptyHint.Visibility = Visibility.Visible;
    }

    private void OnMediaPlaying(string path, double ms, double duration)
    {
        if (state.Mode == ChromeMode.Photo && AnimationShown && string.Equals(path, MediaHost.Path, StringComparison.OrdinalIgnoreCase))
        {
            // zoomed while mpv was starting
            MediaHost.ShowView(ImageHost.View);
            MediaHost.Visibility = Visibility.Visible;
            UpdateZoomMap();
        }
        QueueNext();
        PerfLog.MediaPlaying(path, ms, duration, photoClock);
        photoClock = 0;
    }

    // back from Microsoft Store, the extension may be there now
    private void RetryMissingCodec()
    {
        if (currentPath != null && codecHints != default) ShowContent(currentPath);
    }

    private void HideCodecHints() => ShowCodecHints(null, null);

    // kept here too: a quick failure comes before the overlay exists
    private void ShowCodecHints(MissingCodec? missing, MissingCodec? camera)
    {
        codecHints = (missing, camera);
        chrome?.ShowMissingCodec(missing);
        chrome?.ShowCameraPreview(camera);
    }

    private void ClearPhoto()
    {
        var held = photos.Clear() | ImageHost.Picture != null;
        ImageHost.Show(null);
        if (held) Dispatcher.BeginInvoke(DispatcherPriority.Background, PhotoLoader.Release);
    }

    // the next photo, the previous one, then two more in the browsing direction
    private List<string> PhotoNeighbors()
    {
        if (folder == null || currentPath == null) return [];
        // the side panel may list another kind, the photos are still there
        var items = folder.IndexOf(currentPath) >= 0 ? folder.Items : folder.AllItems;
        var i = IndexIn(items, currentPath);
        if (i < 0) return [];
        List<string> Photos(int step, int count)
        {
            var found = new List<string>();
            for (var j = i + step; j >= 0 && j < items.Count && found.Count < count; j += step)
                if (items[j].Kind == MediaKind.Photo) found.Add(items[j].Path);
            return found;
        }
        var ahead = Photos(lastStep, 3);
        var back = Photos(-lastStep, 1);
        return [.. ahead.Take(1), .. back, .. ahead.Skip(1)];
    }

    // the kind chip follows the opened file, a step inside the panel keeps it
    private void OpenFolder(string path, bool fromPanel)
    {
        var kind = MediaFormats.KindOf(path);
        MediaKind? filter = MediaFormats.IsPlayable(kind) ? kind : null;
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (folder != null && Holds(folder, full))
        {
            if (!fromPanel) folder.Filter = filter;
            return;
        }

        if (fromPanel && folder != null) filter = folder.Filter;
        ReplaceFolder(dir, filter);
    }

    // a folder opens on the file viewed there last, or on its first media file in Explorer order, once the whole list is read
    private void ShowFolder(string dir, bool subfolders)
    {
        currentPath = ErrorLog.CurrentFile = null;
        openFirstFile = true;
        dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        Title = $"{Path.GetFileName(dir)} — Player+";
        EmptyHint.Visibility = Visibility.Collapsed;
        HideCodecHints();
        ClearPhoto();
        MediaHost.Stop();
        ImageHost.Visibility = Visibility.Collapsed;
        MediaHost.Visibility = Visibility.Collapsed;
        state = FolderState(dir);
        ReplaceFolder(dir, null, subfolders || App.Settings.Current.IncludeSubfolders);
        SyncPanels();
        UpdateInfo();
        UpdateSession();
    }

    // a folder opened with its subfolders keeps them while its files are played
    private static bool Holds(FolderModel model, string file)
    {
        if (model.IsList) return IndexIn(model.AllItems, file) >= 0;
        var dir = Path.GetDirectoryName(file);
        if (string.Equals(model.Folder, dir, StringComparison.OrdinalIgnoreCase)) return true;
        return model.Recursive && dir != null
            && dir.StartsWith(Path.TrimEndingDirectorySeparator(model.Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private void ReplaceFolder(string? dir, MediaKind? filter, bool recursive = false)
    {
        folder?.Dispose();
        folder = null;
        if (dir == null) return;
        UseFolder(new FolderModel(dir, recursive, SynchronizationContext.Current) { Filter = filter });
    }

    private void UseFolder(FolderModel model)
    {
        folder?.Dispose();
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
        if (LastViewedIn(model) is { } last)
        {
            model.Filter = MediaFormats.IsPlayable(last.Kind) ? last.Kind : null;
            ShowFile(last.Path, fromPanel: true);
            return;
        }
        if (MediaFolder.FirstToOpen(model.Items) is { } first)
        {
            model.Filter = first.Kind;
            ShowFile(first.Path, fromPanel: true);
            return;
        }
        ShowNoMedia();
    }

    private static async void LoadFolder(FolderModel model)
    {
        PerfLog.WatchFolder(model);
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
        {
            var (position, count) = Place(f, currentPath);
            state = state with { Position = position, Count = count };
        }
        // the folder came in or changed: the song to come may be another
        QueueNext();
        // the neighbours are known once the folder is read
        if (state.Mode == ChromeMode.Photo && currentPath != null && IsVisible) photos.Prefetch(currentPath, PhotoNeighbors());
        chrome?.Apply(state);
        chrome?.SetDeletable(CanDelete);
        // nothing open and no folder: the start view with Open and Recent
        chrome?.ShowStart(state.Mode == ChromeMode.Empty && folder == null);

        var panelShown = App.Settings.Current.ShowPanel && !InPreview;
        var photoSidebar = App.Settings.Current.ShowPhotoSidebar && !InPreview;
        if (!DrawerFits) peek = false;
        var showDrawer = DrawerFits && (SidebarWanted || peek);
        if (showDrawer) EnsureDrawer();
        ZoomMap.Margin = new Thickness(0, 80, 16 + (showDrawer ? FolderDrawer.DrawerWidth : 0), 0);
        if (drawer != null)
        {
            SetDrawerOpen(showDrawer);
            if (!showDrawer && drawer.IsFiltering) drawer.EndFilter(clear: false);
            if (showDrawer)
            {
                drawer.Show(folder!);
                drawer.Binder.SetCurrent(currentPath!);
                if (state.Mode == ChromeMode.Video) ShowPeerSelection(drawer.Binder);
            }
        }

        if (chrome == null) return;
        var photoFolder = folder != null && state.Mode == ChromeMode.Photo;
        var showFilm = panelShown && photoFolder;
        chrome.SetPanel(showFilm, photoFolder, showDrawer, state.Mode == ChromeMode.Photo ? photoSidebar : panelShown);
        if (showFilm)
        {
            chrome.FilmBinder.SetItems(FilmPhotos(folder!));
            chrome.FilmBinder.SetCurrent(currentPath!);
            ShowPeerSelection(chrome.FilmBinder);
        }
    }

    private (IReadOnlyList<FolderEntry> From, List<FolderEntry> Photos) filmPhotos = ([], []);

    // the strip under a photo keeps the folder's photos while the side panel lists another kind
    private List<FolderEntry> FilmPhotos(FolderModel model)
    {
        var all = model.AllItems;
        if (!ReferenceEquals(filmPhotos.From, all)) filmPhotos = (all, all.Where(e => e.Kind == MediaKind.Photo).ToList());
        return filmPhotos.Photos;
    }

    private FolderDrawer EnsureDrawer()
    {
        if (drawer != null) return drawer;
        drawer = new FolderDrawer(this);
        // the drawer lies over the picture in the overlay; mpv's window can't be drawn over
        chrome?.HostDrawer(drawer);
        drawer.Binder.Activated += e => OpenFromSidebar(e.Path);
        drawer.CloseRequested += CloseSidebar;
        drawer.List.ContextMenu = FileMenu();
        return drawer;
    }

    private void SetDrawerOpen(bool open)
    {
        if (drawer == null) return;
        drawer.IsOpen = open;
        // hosted, the overlay slides it; until then there is nothing to animate
        if (chrome != null) chrome.UpdateDrawer();
        else drawer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
    }

    // the small picture-in-picture window is only the video, the mini player only the song
    private bool DrawerFits => folder != null && !InPreview && !InPip && !InMini && state.Mode != ChromeMode.Empty;

    private bool SidebarWanted => state.Mode == ChromeMode.Photo ? App.Settings.Current.ShowPhotoSidebar : App.Settings.Current.ShowPanel;

    // shown for a while by the cursor at the right edge, the setting stays as it was
    private bool peek;

    internal bool Peeking => peek;

    internal bool CanPeek => DrawerFits && drawer is not { IsOpen: true };

    internal void Peek(bool on)
    {
        if (peek == on) return;
        peek = on;
        SyncPanels();
    }

    internal void CloseSidebar()
    {
        if (drawer is not { IsOpen: true }) return;
        if (peek)
        {
            Peek(false);
            if (!SidebarWanted) return;
        }
        if (state.Mode == ChromeMode.Photo) TogglePhotoSidebar();
        else TogglePanel();
    }

    private ContextMenu FileMenu()
    {
        var copy = new MenuItem { Header = "Copy", InputGestureText = ShortcutExtension.Text(Command.CopyFile) };
        var show = new MenuItem { Header = "Show in folder", InputGestureText = ShortcutExtension.Text(Command.ShowInFolder) };
        var delete = new MenuItem { Header = "Delete…", InputGestureText = ShortcutExtension.Text(Command.Delete) };
        copy.Click += (_, _) => CopyFiles();
        show.Click += (_, _) => ShowInFolder();
        delete.Click += (_, _) => DeleteFiles();
        var menu = new ContextMenu { Items = { copy, show, delete } };
        menu.Opened += (_, _) =>
        {
            copy.IsEnabled = show.IsEnabled = HasFile;
            delete.IsEnabled = CanDelete;
        };
        return menu;
    }

    // the first panel build costs 15-30 ms of JIT and templates; the prewarm pays it hidden
    private static readonly FolderEntry[] PrewarmEntries =
        [new(@"C:\prewarm.jpg", MediaKind.Photo), new(@"C:\prewarm.mp4", MediaKind.Video)];

    private void PrewarmPanels()
    {
        EnsureDrawer();
        SetDrawerOpen(true);
        drawer!.Binder.SetItems(PrewarmEntries);
        if (chrome == null) return;
        chrome.SetPanel(film: true, filmFolds: true, drawer: true, active: true);
        chrome.FilmBinder.SetItems(PrewarmEntries);
    }

    internal const string NoRecycleBin = "This drive has no Recycle Bin";

    internal bool HasFile => currentPath != null;

    internal bool CanDelete => currentPath != null && ShellFiles.HasRecycleBin(currentPath);

    // the panel selection when it holds several files, the open file otherwise
    private List<string> Targets()
    {
        var binder = state.Mode == ChromeMode.Photo ? chrome?.FilmBinder : drawer?.Binder;
        var selected = binder?.Selected.Select(e => e.Path).ToList() ?? [];
        if (selected.Count > 1) return selected;
        return currentPath != null ? [currentPath] : [];
    }

    private void MoveOff(IReadOnlyList<string> leaving)
    {
        var gone = new HashSet<string>(leaving, StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<FolderEntry> items = folder?.Items ?? [];
        var i = folder != null && currentPath != null ? folder.IndexOf(currentPath) : -1;
        string? next = null;
        for (var j = i + 1; j < items.Count && next == null; j++)
            if (!gone.Contains(items[j].Path)) next = items[j].Path;
        for (var j = i - 1; j >= 0 && next == null; j--)
            if (!gone.Contains(items[j].Path)) next = items[j].Path;

        if (next != null)
        {
            ShowFile(next, fromPanel: true);
            return;
        }
        // the last file of the folder is going
        currentPath = ErrorLog.CurrentFile = null;
        ClearPhoto();
        MediaHost.Stop();
        ImageHost.Visibility = Visibility.Collapsed;
        MediaHost.Visibility = Visibility.Collapsed;
        if (folder != null) state = FolderState(folder.Folder);
        Title = $"{state.Title} — Player+";
        ShowNoMedia();
        SyncPanels();
        UpdateInfo();
    }

    private void ShowNoMedia()
    {
        LeaveAudio();
        UpdateSession();
        EmptyHint.Text = "No photos, videos or music in this folder";
        EmptyHint.Visibility = Visibility.Visible;
    }

    private static ChromeState FolderState(string dir) =>
        new(ChromeMode.Empty, Path.GetFileName(dir) is { Length: > 0 } name ? name : dir, Path.GetDirectoryName(dir) ?? "", 0, 0);

    // stays within the kind on screen; a list showing another kind is passed over
    private void Step(int step)
    {
        if (folder == null || currentPath == null || CurrentKind is not { } kind) return;
        if (SongShown)
        {
            StepSong(step);
            return;
        }
        var items = folder.IndexOf(currentPath) >= 0 ? folder.Items : folder.AllItems;
        var next = FolderKinds.Step(items, IndexIn(items, currentPath), step, kind);
        if (next >= 0) ShowFile(items[next].Path, fromPanel: true);
    }

    private async void StepFolder(int step)
    {
        if (folder == null) return;
        var filter = folder.Filter ?? CurrentKind;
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
        photos.Prewarm();
        // hidden, not collapsed: the video window gets built, so mpv starts its output now and not on the first video
        if (MediaHost.Visibility == Visibility.Collapsed) MediaHost.Visibility = Visibility.Hidden;
        MediaHost.Warm();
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
        prewarmed.TrySetResult();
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
