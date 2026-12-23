using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Recent;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private static readonly string MediaFilter = BuildFilter();
    private DispatcherTimer? recentSave;
    private bool inSystemDialog;

    // the open folder is left out, it is already on screen
    internal IReadOnlyList<RecentEntry> RecentFolders(int count) =>
        App.Recent.Entries.Where(e => folder == null || !SameFolder(e.Folder, folder.Folder)).Take(count).ToList();

    internal void AcceptDrops(UIElement target)
    {
        target.AllowDrop = true;
        DragEventHandler over = (_, e) =>
        {
            // Copy, never Move: Shift means subfolders here, not a move for Explorer
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? e.AllowedEffects & (DragDropEffects.Copy | DragDropEffects.Link) : DragDropEffects.None;
            if ((e.Effects & DragDropEffects.Copy) != 0) e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        target.DragEnter += over;
        target.DragOver += over;
        target.Drop += (_, e) =>
        {
            e.Handled = true;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                OpenDropped(paths, (e.KeyStates & DragDropKeyStates.ShiftKey) != 0);
        };
    }

    internal void OpenDropped(IReadOnlyList<string> paths, bool subfolders)
    {
        if (paths.Count == 0 || InPreview || modal != null || inSystemDialog) return;
        if (AddSubtitles(paths)) return;
        if (Directory.Exists(paths[0]))
            ShowFolder(paths[0], subfolders);
        else if (File.Exists(paths[0]))
            ShowPicked(paths[0]);
        Activate();
    }

    internal void PickFile()
    {
        var dialog = new OpenFileDialog { Title = "Open file", Filter = MediaFilter, InitialDirectory = PickerFolder() };
        if (ShowSystemDialog(dialog)) ShowPicked(dialog.FileName);
    }

    internal void PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Open folder", InitialDirectory = PickerFolder() };
        if (ShowSystemDialog(dialog)) ShowFolder(dialog.FolderName, User32.IsShiftDown());
    }

    internal void OpenRecent(RecentEntry entry)
    {
        if (!Directory.Exists(entry.Folder))
        {
            App.Recent.Remove(entry.Folder);
            SaveRecent();
            chrome?.ShowToast("Folder not found");
            SyncPanels();
            return;
        }
        ShowFolder(entry.Folder, entry.Subfolders);
    }

    internal void ClearRecent()
    {
        App.Recent.Clear();
        SaveRecent();
        SyncPanels();
    }

    // the system picker disables only its owner, the overlay; this window is disabled by hand
    private bool ShowSystemDialog(CommonDialog dialog)
    {
        if (modal != null || inSystemDialog) return false;
        inSystemDialog = true;
        Dim(true);
        User32.EnableWindow(Hwnd, false);
        try
        {
            return dialog.ShowDialog(chrome is { IsVisible: true } ? chrome : this) == true;
        }
        finally
        {
            User32.EnableWindow(Hwnd, true);
            inSystemDialog = false;
            Dim(false);
            if (IsVisible && WindowState != WindowState.Minimized) Activate();
        }
    }

    private string PickerFolder() => folder?.Folder ?? App.Recent.Entries.FirstOrDefault()?.Folder ?? "";

    // each step updates the folder's last file; the write waits for a pause
    private void Remember(string path)
    {
        if (folder == null || prewarming || InPreview) return;
        App.Recent.Touch(folder.IsList ? Path.GetDirectoryName(path) ?? folder.Folder : folder.Folder, path, folder.Recursive, DateTime.UtcNow);
        if (recentSave == null)
        {
            recentSave = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            recentSave.Tick += (_, _) => SaveRecent();
        }
        recentSave.Stop();
        recentSave.Start();
    }

    private void SaveRecent()
    {
        recentSave?.Stop();
        if (!App.Recent.IsDirty) return;
        try
        {
            App.Recent.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // tried again on the next change
        }
    }

    private static FolderEntry? LastViewedIn(FolderModel model)
    {
        if (App.Recent.Find(model.Folder) is not { LastFile: { } last }) return null;
        var i = model.IndexOf(last);
        return i >= 0 ? model.Items[i] : null;
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    private static string BuildFilter()
    {
        string Pattern(Func<MediaKind, bool> pick) =>
            string.Join(";", MediaFormats.Extensions.Where(p => pick(p.Value)).Select(p => "*" + p.Key));
        return $"Photos, video and music|{Pattern(MediaFormats.IsPlayable)}"
            + $"|Photos|{Pattern(k => k == MediaKind.Photo)}"
            + $"|Video|{Pattern(k => k == MediaKind.Video)}"
            + $"|Music|{Pattern(k => k == MediaKind.Audio)}"
            + "|All files|*.*";
    }
}
