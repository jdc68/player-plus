using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlayerPlus.Core.Recent;

public sealed record RecentEntry(string Folder, string? LastFile, bool Subfolders, DateTime OpenedAt);

public sealed class RecentList
{
    public const int MaxEntries = 200;

    private readonly List<RecentEntry> entries;

    private RecentList(string file, List<RecentEntry> entries)
    {
        File = file;
        this.entries = entries;
    }

    public static string DefaultFile => Path.Combine(AppPaths.DataFolder, "recent.json");

    public string File { get; }

    public IReadOnlyList<RecentEntry> Entries => entries;

    public bool IsDirty { get; private set; }

    public static RecentList Load(string file)
    {
        try
        {
            using var stream = System.IO.File.OpenRead(file);
            var read = JsonSerializer.Deserialize(stream, RecentJson.Default.RecentFile)?.Entries ?? [];
            var valid = read.Where(e => !string.IsNullOrWhiteSpace(e.Folder))
                .DistinctBy(e => Key(e.Folder), StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(e => e.OpenedAt)
                .Take(MaxEntries)
                .ToList();
            return new RecentList(file, valid);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new RecentList(file, []);
        }
    }

    public RecentEntry? Find(string folder)
    {
        var key = Key(folder);
        return entries.FirstOrDefault(e => string.Equals(Key(e.Folder), key, StringComparison.OrdinalIgnoreCase));
    }

    public void Touch(string folder, string? lastFile, bool subfolders, DateTime now)
    {
        Remove(folder);
        entries.Insert(0, new RecentEntry(Key(folder), lastFile, subfolders, now));
        if (entries.Count > MaxEntries) entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
        IsDirty = true;
    }

    public void Remove(string folder)
    {
        var key = Key(folder);
        if (entries.RemoveAll(e => string.Equals(Key(e.Folder), key, StringComparison.OrdinalIgnoreCase)) > 0) IsDirty = true;
    }

    public void Clear()
    {
        entries.Clear();
        IsDirty = true;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        var temp = File + ".tmp";
        using (var stream = System.IO.File.Create(temp))
            JsonSerializer.Serialize(stream, new RecentFile([.. entries]), RecentJson.Default.RecentFile);
        System.IO.File.Move(temp, File, overwrite: true);
        IsDirty = false;
    }

    private static string Key(string folder) => Path.TrimEndingDirectorySeparator(folder);
}

internal sealed record RecentFile(List<RecentEntry> Entries);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(RecentFile))]
internal sealed partial class RecentJson : JsonSerializerContext;
