using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlayerPlus.Core.Playback;

public sealed record PositionEntry(string Path, double Position, double Duration, DateTime SavedAt);

public sealed class PositionStore
{
    public const int MaxEntries = 1000;
    // shorter files always start from the beginning
    public const double MinDuration = 5 * 60;
    // a few seconds in is still the start, the last half minute is the credits
    public const double SkipStart = 10;
    public const double SkipEnd = 30;

    private readonly List<PositionEntry> entries;
    private readonly Lock gate = new();
    private readonly Lock fileGate = new();

    private PositionStore(string file, List<PositionEntry> entries)
    {
        File = file;
        this.entries = entries;
    }

    public static string DefaultFile => System.IO.Path.Combine(AppPaths.DataFolder, "positions.json");

    public string File { get; }

    public int Count
    {
        get
        {
            lock (gate) return entries.Count;
        }
    }

    public bool IsDirty { get; private set; }

    public static PositionStore Load(string file)
    {
        try
        {
            using var stream = System.IO.File.OpenRead(file);
            var read = JsonSerializer.Deserialize(stream, PositionJson.Default.PositionFile)?.Entries ?? [];
            var valid = read.Where(e => !string.IsNullOrWhiteSpace(e.Path) && double.IsFinite(e.Position) && e.Position > 0)
                .OrderByDescending(e => e.SavedAt)
                .DistinctBy(e => e.Path, StringComparer.OrdinalIgnoreCase)
                .Take(MaxEntries)
                .ToList();
            return new PositionStore(file, valid);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new PositionStore(file, []);
        }
    }

    // where to start the file, or null for the beginning
    public double? Find(string path)
    {
        lock (gate)
        {
            var entry = entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
            return entry?.Position;
        }
    }

    // a short file, the first seconds or the last half minute forget the place
    public void Remember(string path, double position, double duration, DateTime now)
    {
        lock (gate)
        {
            var removed = entries.RemoveAll(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)) > 0;
            if (duration < MinDuration || !double.IsFinite(position) || position < SkipStart || position > duration - SkipEnd)
            {
                if (removed) IsDirty = true;
                return;
            }
            entries.Insert(0, new PositionEntry(path, position, duration, now));
            if (entries.Count > MaxEntries) entries.RemoveRange(MaxEntries, entries.Count - MaxEntries);
            IsDirty = true;
        }
    }

    public void Save()
    {
        PositionFile copy;
        lock (gate)
        {
            copy = new PositionFile([.. entries]);
            IsDirty = false;
        }
        lock (fileGate)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(File)!);
            var temp = File + ".tmp";
            using (var stream = System.IO.File.Create(temp))
                JsonSerializer.Serialize(stream, copy, PositionJson.Default.PositionFile);
            System.IO.File.Move(temp, File, overwrite: true);
        }
    }
}

internal sealed record PositionFile(List<PositionEntry> Entries);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(PositionFile))]
internal sealed partial class PositionJson : JsonSerializerContext;
