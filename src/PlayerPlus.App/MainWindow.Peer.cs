using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using PlayerPlus.App.Panels;
using PlayerPlus.App.Views;
using PlayerPlus.Core;
using PlayerPlus.Core.Diagnostics;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Instance;
using PlayerPlus.Interop;
using Command = PlayerPlus.Core.Input.Command;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private const uint PreviewPlacement = User32.SWP_NOZORDER | User32.SWP_NOACTIVATE;

    private readonly TaskCompletionSource prewarmed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private (string? Pipe, bool Sync) peer;
    // what Explorer+ just asked for isn't told back to it
    private bool fromPeer;
    private IReadOnlySet<string>? peerSelection;
    private User32.WINDOWPLACEMENT? beforePreview;

    internal bool InPreview => beforePreview != null;

    // docs/ipc.md; false makes Explorer+ fall back to its own way
    internal async Task<bool> Take(OpenRequest request)
    {
        switch (request.Command)
        {
            case OpenRequest.OpenListCommand:
                return OpenList(request);
            case OpenRequest.PreviewCommand:
                // a player started for this look is still warming up behind the scenes
                if (prewarming) await prewarmed.Task;
                return ShowPreview(request);
            case OpenRequest.PreviewCloseCommand:
                ClosePreview(notify: false);
                return true;
            default:
                Open(request);
                return true;
        }
    }

    private bool OpenList(OpenRequest request)
    {
        if (request.List is not { Files: { } files } list || MakeList(list, files) is not { } model) return false;
        modal?.Close();
        if (inSystemDialog)
        {
            model.Dispose();
            return false;
        }
        ClosePreview(notify: false);
        photoClock = request.ClientStartedAt;
        peer = (list.From, list.Sync);
        peerSelection = list.Selected.Count > 1 ? list.Selected.ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        ShowFromList(model, CurrentIn(model, list), keepPlaying: true);
        Surface(request);
        if (chrome != null) peerSelection = null;
        if (list.Slideshow != InSlideshow) ToggleSlideshow();
        return true;
    }

    // the player is one window: one in use isn't taken away for a look
    private bool ShowPreview(OpenRequest request)
    {
        if (request.List is not { } list || modal != null || inSystemDialog || (IsVisible && !InPreview)) return false;
        var model = list.Files is { } files ? MakeList(list, files) : InPreview ? folder : null;
        if (model == null) return false;
        if (!InPreview) EnterPreview(list.Bounds);
        peer = (list.From, true);
        photoClock = request.ClientStartedAt;
        ShowFromList(model, CurrentIn(model, list), keepPlaying: true);
        if (!IsVisible) Show();
        return true;
    }

    private static FolderModel? MakeList(PeerList list, IReadOnlyList<string> files)
    {
        var dir = Path.GetDirectoryName(list.Current ?? files.FirstOrDefault());
        if (string.IsNullOrEmpty(dir)) return null;
        var model = new FolderModel(files, dir, list.Title, SynchronizationContext.Current);
        if (model.AllItems.Count > 0) return model;
        model.Dispose();
        return null;
    }

    private static FolderEntry CurrentIn(FolderModel model, PeerList list)
    {
        var i = list.Current != null ? IndexIn(model.AllItems, list.Current) : -1;
        return model.AllItems[Math.Max(i, 0)];
    }

    private void ShowFromList(FolderModel model, FolderEntry entry, bool keepPlaying)
    {
        if (model != folder)
        {
            openFirstFile = false;
            UseFolder(model);
        }
        model.Filter = entry.Kind;
        // a cold start opens the file first and gets its list a moment later
        if (keepPlaying && Same(currentPath, entry.Path) && Same(MediaHost.Path, entry.Path) && !MediaHost.Paused && !MediaHost.AtEnd)
        {
            SyncPanels();
            return;
        }
        fromPeer = true;
        try
        {
            ShowFile(entry.Path, fromPanel: true);
        }
        finally
        {
            fromPeer = false;
        }
    }

    private void ShowPeerSelection(PanelBinder binder)
    {
        if (peerSelection == null) return;
        binder.Select(peerSelection);
        peerSelection = null;
    }

    private void SyncPeer(string path)
    {
        if (!fromPeer && peer is { Sync: true, Pipe: { } pipe } && folder is { IsList: true }) PeerClient.Send(pipe, PeerMessages.SelectSync(path));
    }

    // Explorer+ undoes it with its own Ctrl+Z; one that isn't running has no history to add to
    private void ReportDeleted(IReadOnlyList<(string Path, string? Bin)> recycled)
    {
        if (recycled.Count == 0) return;
        var pipe = peer.Pipe ?? PeerMessages.DefaultPipe(Kernel32.CurrentSessionId(), Environment.GetEnvironmentVariable(AppPaths.ProfileVariable));
        PeerClient.Send(pipe, PeerMessages.Deleted(recycled.Select(r => new DeletedFile(r.Path, r.Bin)).ToList()));
    }

    // above Explorer+, without taking its focus: the arrows and Space still go to its list
    private void EnterPreview(IReadOnlyList<int>? bounds)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        if (InPip) LeavePip();
        LeaveMini();
        if (!placed) Center();
        beforePreview = User32.Placement(hwnd);
        ShowInTaskbar = false;
        ShowActivated = false;
        Quietly(() =>
        {
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            if (bounds is [var x, var y, var w, var h]) User32.SetWindowPos(hwnd, 0, x, y, w, h, PreviewPlacement);
        });
        ApplyPin();
        chrome?.SetPreview(true);
    }

    private void ClosePreview(bool notify)
    {
        if (beforePreview is not { } placement) return;
        var focused = IsActive;
        // Explorer+ may be about to delete the file, the answer says it is free
        MediaHost.Release();
        Hide();
        beforePreview = null;
        var maximized = placement.ShowCmd == User32.SW_SHOWMAXIMIZED;
        placement.ShowCmd = User32.SW_HIDE;
        Quietly(() => User32.SetWindowPlacement(Hwnd, placement));
        if (maximized) WindowState = WindowState.Maximized;
        ShowInTaskbar = true;
        ShowActivated = true;
        ApplyPin();
        chrome?.SetPreview(false);

        // the next plain open starts clean
        folder?.Dispose();
        folder = null;
        currentPath = ErrorLog.CurrentFile = null;
        LeaveAudio();
        HideCodecHints();
        state = new ChromeState(ChromeMode.Empty, "Player+", "", 0, 0);
        Title = "Player+";
        SyncPanels();
        if (notify && peer.Pipe is { } pipe) PeerClient.Send(pipe, PeerMessages.PreviewClosed(), giveFocus: focused);
        peer = default;
        // a player that isn't to stay in the background goes, unless a file is on its way in
        if (!App.Settings.Current.KeepRunning) Dispatcher.BeginInvoke(() => { if (!IsVisible) Exit(); });
    }

    // after a click on the look it has the keys itself
    private bool PreviewKey(Key key)
    {
        switch (key)
        {
            case Key.Space or Key.Escape: ClosePreview(notify: true); return true;
            case Key.Left or Key.Up: StepPreview(-1); return true;
            case Key.Right or Key.Down: StepPreview(1); return true;
            default: return false;
        }
    }

    // through every kind, as the list in Explorer+ goes
    private void StepPreview(int step)
    {
        if (folder is not { } model || currentPath == null) return;
        var i = IndexIn(model.AllItems, currentPath) + step;
        if (i < 0 || i >= model.AllItems.Count) return;
        var entry = model.AllItems[i];
        model.Filter = entry.Kind;
        ShowFile(entry.Path, fromPanel: true);
    }

    private static bool FitsPreview(Command command) => command is Command.PlayPause or Command.Mute or Command.PreviousFile or Command.NextFile
        or (>= Command.SeekBack and <= Command.FrameForward) or Command.VolumeUp or Command.VolumeDown
        or (>= Command.ZoomIn and <= Command.PixelMode);
}
