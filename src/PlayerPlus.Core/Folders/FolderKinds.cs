using PlayerPlus.Core.Formats;

namespace PlayerPlus.Core.Folders;

public static class FolderKinds
{
    public static readonly MediaKind[] Order = [MediaKind.Photo, MediaKind.Video, MediaKind.Audio];

    // the kinds a folder holds, in switcher order, with how many files each
    public static List<(MediaKind Kind, int Count)> Count(IReadOnlyList<FolderEntry> items)
    {
        int photo = 0, video = 0, audio = 0;
        foreach (var e in items)
        {
            switch (e.Kind)
            {
                case MediaKind.Photo: photo++; break;
                case MediaKind.Video: video++; break;
                case MediaKind.Audio: audio++; break;
            }
        }
        var counts = new List<(MediaKind, int)>(3);
        if (photo > 0) counts.Add((MediaKind.Photo, photo));
        if (video > 0) counts.Add((MediaKind.Video, video));
        if (audio > 0) counts.Add((MediaKind.Audio, audio));
        return counts;
    }

    // the nearest file of the kind in that direction, -1 past the end; from -1 starts at an end
    public static int Step(IReadOnlyList<FolderEntry> items, int from, int step, MediaKind kind)
    {
        var start = from >= 0 ? from : step > 0 ? -1 : items.Count;
        for (var i = start + step; i >= 0 && i < items.Count; i += step)
        {
            if (items[i].Kind == kind) return i;
        }
        return -1;
    }

    // place among the files of its kind, from 1; 0 when the file isn't listed
    public static (int Position, int Count) Place(IReadOnlyList<FolderEntry> items, string path, MediaKind kind)
    {
        int position = 0, count = 0;
        foreach (var e in items)
        {
            if (e.Kind != kind) continue;
            count++;
            if (position == 0 && string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)) position = count;
        }
        return (position, count);
    }

    // the neighbouring kind among those present, round the end
    public static MediaKind? Next(IReadOnlyList<(MediaKind Kind, int Count)> present, MediaKind current, int step)
    {
        if (present.Count < 2) return null;
        var i = -1;
        for (var j = 0; j < present.Count; j++)
        {
            if (present[j].Kind == current) i = j;
        }
        if (i < 0) return present[0].Kind;
        return present[((i + step) % present.Count + present.Count) % present.Count].Kind;
    }
}

// the file last viewed of each kind in each folder, for this session
public sealed class KindMemory
{
    private readonly Dictionary<string, string> last = new(StringComparer.OrdinalIgnoreCase);

    public void Remember(string folder, MediaKind kind, string path) => last[Key(folder, kind)] = path;

    public string? Recall(string folder, MediaKind kind) => last.GetValueOrDefault(Key(folder, kind));

    private static string Key(string folder, MediaKind kind) => $"{kind}|{Path.TrimEndingDirectorySeparator(folder)}";
}
