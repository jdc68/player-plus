namespace PlayerPlus.Core.Formats;

public enum MediaKind
{
    Unknown,
    Photo,
    Video,
    Audio,
    Subtitle,
}

public static class MediaFormats
{
    // PLAN.md 2.3
    public static IReadOnlyDictionary<string, MediaKind> Extensions { get; } = Build(
        (MediaKind.Video, [
            ".mp4", ".m4v", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".asf", ".flv",
            ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".vob", ".3gp", ".ogv",
        ]),
        (MediaKind.Audio, [
            ".mp3", ".aac", ".m4a", ".flac", ".opus", ".ogg", ".oga", ".wav", ".aiff", ".aif",
            ".wma", ".ape", ".wv", ".dsf", ".dff",
        ]),
        (MediaKind.Subtitle, [".srt", ".ass", ".ssa", ".vtt", ".sup", ".idx", ".sub"]),
        (MediaKind.Photo, [
            ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico",
            ".heic", ".heif", ".avif", ".jxl", ".svg",
            ".dng", ".cr2", ".cr3", ".nef", ".arw", ".raf", ".orf",
        ]));

    private static readonly Dictionary<string, MediaKind>.AlternateLookup<ReadOnlySpan<char>> SpanLookup =
        ((Dictionary<string, MediaKind>)Extensions).GetAlternateLookup<ReadOnlySpan<char>>();

    public static MediaKind KindOf(string path) => KindOf(path.AsSpan());

    public static MediaKind KindOf(ReadOnlySpan<char> path) =>
        SpanLookup.TryGetValue(Path.GetExtension(path), out var kind) ? kind : MediaKind.Unknown;

    public static bool IsPlayable(MediaKind kind) => kind is MediaKind.Photo or MediaKind.Video or MediaKind.Audio;

    private static Dictionary<string, MediaKind> Build(params (MediaKind Kind, string[] Extensions)[] groups)
    {
        var map = new Dictionary<string, MediaKind>(StringComparer.OrdinalIgnoreCase);
        foreach (var (kind, extensions) in groups)
        {
            foreach (var ext in extensions) map.Add(ext, kind);
        }
        return map;
    }
}
