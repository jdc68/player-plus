using System.IO.Enumeration;
using PlayerPlus.Core.Formats;
using PlayerPlus.Interop;

namespace PlayerPlus.Core.Folders;

public sealed record FolderEntry(string Path, MediaKind Kind)
{
    public string Name { get; } = System.IO.Path.GetFileName(Path);
    public int Index { get; set; }

    public bool Equals(FolderEntry? other) =>
        other is not null && string.Equals(Path, other.Path, StringComparison.Ordinal) && Kind == other.Kind;

    public override int GetHashCode() => HashCode.Combine(Path, Kind);
}

public static class MediaFolder
{
    // Explorer's order, by StrCmpLogicalW
    public static readonly Comparison<string> NameOrder = Shlwapi.StrCmpLogicalW;

    // hidden and system entries are skipped, as Explorer does by default
    private static readonly EnumerationOptions Options = new() { IgnoreInaccessible = true };
    private static readonly EnumerationOptions RecursiveOptions = new() { IgnoreInaccessible = true, RecurseSubdirectories = true };

    // NtQueryDirectoryFile with a large buffer underneath, names of other files are never allocated
    public static IEnumerable<FolderEntry> Scan(string folder, bool recursive = false) =>
        new FileSystemEnumerable<FolderEntry>(
            folder,
            (ref FileSystemEntry e) => new FolderEntry(e.ToFullPath(), MediaFormats.KindOf(e.FileName)),
            recursive ? RecursiveOptions : Options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) =>
                !e.IsDirectory && MediaFormats.IsPlayable(MediaFormats.KindOf(e.FileName)),
        };

    // a folder opens on the kind most of it is (photo wins a tie), at its first file
    public static FolderEntry? FirstToOpen(IReadOnlyList<FolderEntry> sorted)
    {
        if (sorted.Count == 0) return null;
        var kind = sorted.GroupBy(e => e.Kind).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
        return sorted.First(e => e.Kind == kind);
    }

    // next folder on the same level that has media in it, null at either end
    public static string? Sibling(string folder, int step)
    {
        ArgumentOutOfRangeException.ThrowIfZero(step);
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var parent = Path.GetDirectoryName(folder);
        if (parent == null) return null;

        string[] folders;
        try
        {
            folders = Directory.GetDirectories(parent, "*", Options);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        Array.Sort(folders, NameOrder);
        var i = Array.FindIndex(folders, f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        if (i < 0) return null;
        for (i += Math.Sign(step); i >= 0 && i < folders.Length; i += Math.Sign(step))
        {
            if (HasMedia(folders[i])) return folders[i];
        }
        return null;
    }

    private static bool HasMedia(string folder)
    {
        try
        {
            return Scan(folder).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
