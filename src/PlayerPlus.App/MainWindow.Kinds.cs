using System.IO;
using System.Windows;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private readonly KindMemory kindMemory = new();

    private MediaKind? CurrentKind => currentPath != null && MediaFormats.KindOf(currentPath) is var kind && FolderKinds.Order.Contains(kind) ? kind : null;

    // Ctrl+Tab: the next kind opens where it was left in this folder, or on its first file
    private void StepKind(int step)
    {
        if (folder == null || CurrentKind is not { } kind) return;
        if (FolderKinds.Next(FolderKinds.Count(folder.AllItems), kind, step) is not { } next) return;
        var all = folder.AllItems;
        var path = kindMemory.Recall(folder.Folder, next) is { } last && IndexIn(all, last) >= 0
            ? last
            : all.FirstOrDefault(e => e.Kind == next)?.Path;
        if (path == null) return;
        KeepSidebar(next);
        ShowFile(path, fromPanel: false);
    }

    // a file of another kind picked from the side panel opens with the panel still there
    private void OpenFromSidebar(string path)
    {
        if (MediaFormats.KindOf(path) is var kind && FolderKinds.Order.Contains(kind)) KeepSidebar(kind);
        ShowFile(path, fromPanel: true);
    }

    private void KeepSidebar(MediaKind kind)
    {
        if (drawer is not { Visibility: Visibility.Visible } || kind == CurrentKind) return;
        if (kind == MediaKind.Photo) App.Settings.Current.ShowPhotoSidebar = true;
        else if (kind == MediaKind.Audio) App.Settings.Current.ShowTrackList = true;
        else App.Settings.Current.ShowPanel = true;
        SaveSettings();
    }

    private void RememberKind(string path)
    {
        if (folder != null && CurrentKind is { } kind) kindMemory.Remember(folder.Folder, kind, Path.GetFullPath(path));
    }

    // the counter counts the files of the kind on screen
    private (int Position, int Count) Place(FolderModel model, string path)
    {
        if (CurrentKind is not { } kind) return (model.IndexOf(path) + 1, model.Items.Count);
        var place = FolderKinds.Place(model.Items, path, kind);
        return place.Position > 0 ? place : FolderKinds.Place(model.AllItems, path, kind);
    }

    private static int IndexIn(IReadOnlyList<FolderEntry> items, string path)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }
}
