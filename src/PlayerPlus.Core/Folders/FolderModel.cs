using System.Diagnostics;
using PlayerPlus.Core.Formats;

namespace PlayerPlus.Core.Folders;

public sealed class FolderModel : IDisposable
{
    // the first rows go out early, the rest follow in batches
    private const int BatchSize = 512;
    private static readonly TimeSpan BatchTime = TimeSpan.FromMilliseconds(50);

    private readonly Lock gate = new();
    private readonly SynchronizationContext? context;
    private HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> removedWhileLoading = new(StringComparer.OrdinalIgnoreCase);
    private volatile FolderEntry[] all = [];
    private volatile FolderEntry[] items = [];
    private MediaKind? filter;
    private string nameFilter = "";
    // a list from Explorer+ keeps the order it came in; a file that comes back takes its old place
    private readonly Dictionary<string, int>? ranks;
    // folders of a list that are watched, a search may span thousands
    private const int MaxWatched = 32;
    private readonly List<FileSystemWatcher> watchers = [];
    private bool loaded;
    private bool disposed;

    public FolderModel(string folder, bool recursive = false, SynchronizationContext? context = null)
    {
        Folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        Recursive = recursive;
        this.context = context;
    }

    public FolderModel(IReadOnlyList<string> files, string folder, string? title, SynchronizationContext? context = null)
        : this(folder, recursive: false, context)
    {
        Title = title;
        ranks = new Dictionary<string, int>(files.Count, StringComparer.OrdinalIgnoreCase);
        var entries = new List<FolderEntry>(files.Count);
        foreach (var file in files)
        {
            var kind = MediaFormats.KindOf(file);
            if (!MediaFormats.IsPlayable(kind) || !ranks.TryAdd(file, ranks.Count)) continue;
            paths.Add(file);
            entries.Add(new FolderEntry(file, kind));
        }
        all = [.. entries];
        items = Filtered();
        loaded = true;
    }

    public bool IsList => ranks != null;

    public string? Title { get; }

    // raised on the context given to the constructor, inline without one
    public event EventHandler? Changed;

    public string Folder { get; }

    public bool Recursive { get; }

    public bool IsLoaded => loaded;

    public IReadOnlyList<FolderEntry> Items => items;

    // every file, whatever the filters
    public IReadOnlyList<FolderEntry> AllItems => all;

    // null shows every kind
    public MediaKind? Filter
    {
        get => filter;
        set
        {
            lock (gate)
            {
                if (filter == value) return;
                filter = value;
                items = Filtered();
            }
            Raise();
        }
    }

    // part of the name, any case; empty shows all
    public string NameFilter
    {
        get => nameFilter;
        set
        {
            lock (gate)
            {
                if (nameFilter == value) return;
                nameFilter = value;
                items = Filtered();
            }
            Raise();
        }
    }

    public int IndexOf(string path)
    {
        var list = items;
        for (var i = 0; i < list.Length; i++)
        {
            if (string.Equals(list[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
        }
        return -1;
    }

    public Task LoadAsync(CancellationToken cancel = default) => Task.Run(() => Load(cancel), cancel);

    public void Dispose()
    {
        FileSystemWatcher[] open;
        lock (gate)
        {
            disposed = true;
            open = [.. watchers];
        }
        foreach (var w in open) w.Dispose();
    }

    private void Load(CancellationToken cancel)
    {
        if (ranks != null)
        {
            string[] folders;
            lock (gate) folders = [.. ranks.Keys.Select(p => Path.GetDirectoryName(p) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxWatched)];
            foreach (var dir in folders)
            {
                cancel.ThrowIfCancellationRequested();
                Watch(dir);
            }
            return;
        }
        Watch(Folder);
        var batch = new List<FolderEntry>();
        var clock = Stopwatch.StartNew();
        foreach (var entry in MediaFolder.Scan(Folder, Recursive))
        {
            cancel.ThrowIfCancellationRequested();
            batch.Add(entry);
            if (batch.Count < BatchSize && clock.Elapsed < BatchTime) continue;
            Merge(batch);
            batch = [];
            clock.Restart();
        }
        Merge(batch);
        lock (gate)
        {
            loaded = true;
            removedWhileLoading.Clear();
        }
        Raise();
    }

    private void Watch(string dir)
    {
        var w = new FileSystemWatcher
        {
            IncludeSubdirectories = Recursive,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            InternalBufferSize = 64 * 1024,
        };
        w.Created += (_, e) => Added(e.FullPath);
        w.Deleted += (_, e) => Removed(e.FullPath);
        w.Renamed += (_, e) =>
        {
            if (ranks != null)
            {
                lock (gate)
                {
                    if (ranks.TryGetValue(e.OldFullPath, out var rank)) ranks[e.FullPath] = rank;
                }
            }
            Removed(e.OldFullPath);
            Added(e.FullPath);
        };
        // events were lost, only a fresh scan is reliable
        w.Error += (_, _) => Rescan();
        lock (gate)
        {
            if (disposed)
            {
                w.Dispose();
                return;
            }
            watchers.Add(w);
        }
        try
        {
            w.Path = dir;
            w.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or PlatformNotSupportedException)
        {
            // some network shares can't be watched: the list just stays as scanned
        }
    }

    private void Added(string path)
    {
        lock (gate)
        {
            removedWhileLoading.Remove(path);
            if (ranks != null && !ranks.ContainsKey(path)) return;
        }
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) return;
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (Recursive) Merge(MediaFolder.Scan(path, true).ToList());
                return;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }

        var kind = MediaFormats.KindOf(path);
        if (MediaFormats.IsPlayable(kind)) Merge([new FolderEntry(path, kind)]);
    }

    // for files deleted here: the folder of a list may not be watched
    public void Forget(IEnumerable<string> gone)
    {
        foreach (var path in gone) Removed(path);
    }

    private void Removed(string path)
    {
        var under = Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar;
        lock (gate)
        {
            if (!loaded) removedWhileLoading.Add(path);
            var kept = new List<FolderEntry>(all.Length);
            foreach (var e in all)
            {
                if (string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)
                    || e.Path.StartsWith(under, StringComparison.OrdinalIgnoreCase))
                    paths.Remove(e.Path);
                else
                    kept.Add(e);
            }
            if (kept.Count == all.Length) return;
            all = [.. kept];
            items = Filtered();
        }
        Raise();
    }

    private void Rescan()
    {
        List<FolderEntry> fresh;
        try
        {
            string[]? listed = null;
            if (ranks != null) lock (gate) listed = [.. ranks.Keys];
            fresh = listed != null
                ? listed.Where(File.Exists).Select(p => new FolderEntry(p, MediaFormats.KindOf(p))).ToList()
                : MediaFolder.Scan(Folder, Recursive).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            fresh = [];
        }
        lock (gate)
        {
            fresh.Sort(InOrder);
            if (disposed) return;
            paths = new HashSet<string>(fresh.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
            all = [.. fresh];
            items = Filtered();
        }
        Raise();
    }

    private void Merge(List<FolderEntry> batch)
    {
        if (batch.Count == 0) return;
        lock (gate)
        {
            batch.Sort(InOrder);
            if (disposed) return;
            var fresh = batch.FindAll(e => !removedWhileLoading.Contains(e.Path) && paths.Add(e.Path));
            if (fresh.Count == 0) return;
            all = MergeSorted(all, fresh);
            items = Filtered();
        }
        Raise();
    }

    private FolderEntry[] MergeSorted(FolderEntry[] a, List<FolderEntry> b)
    {
        var result = new FolderEntry[a.Length + b.Count];
        int i = 0, j = 0, k = 0;
        while (i < a.Length && j < b.Count)
            result[k++] = InOrder(a[i], b[j]) <= 0 ? a[i++] : b[j++];
        while (i < a.Length) result[k++] = a[i++];
        while (j < b.Count) result[k++] = b[j++];
        return result;
    }

    private int InOrder(FolderEntry a, FolderEntry b) =>
        ranks != null ? ranks[a.Path].CompareTo(ranks[b.Path]) : MediaFolder.NameOrder(a.Path, b.Path);

    private FolderEntry[] Filtered()
    {
        var kind = filter;
        var text = nameFilter;
        var result = (kind == null && text.Length == 0) ? all : Array.FindAll(all, e =>
            (kind == null || e.Kind == kind) && e.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
        for (var i = 0; i < result.Length; i++)
            result[i].Index = i + 1;
        return result;
    }

    private void Raise()
    {
        if (context != null)
            context.Post(_ => Changed?.Invoke(this, EventArgs.Empty), null);
        else
            Changed?.Invoke(this, EventArgs.Empty);
    }
}
