using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PlayerPlus.Core.Playback;

// Time is null in a file without time marks
public readonly record struct LyricLine(double? Time, string Text);

public static partial class Lyrics
{
    private const int MaxBytes = 1 << 20;

    public static string FileFor(string song) => Path.ChangeExtension(song, ".lrc");

    public static IReadOnlyList<LyricLine> Load(string song)
    {
        try
        {
            var file = new FileInfo(FileFor(song));
            return file.Exists && file.Length <= MaxBytes ? Parse(Decode(File.ReadAllBytes(file.FullName))) : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    public static IReadOnlyList<LyricLine> Parse(string text)
    {
        var timed = new List<LyricLine>();
        var plain = new List<LyricLine>();
        var offset = 0.0;
        foreach (var raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.Trim();
            var times = new List<double>();
            while (TimeMark().Match(line) is { Success: true } mark)
            {
                times.Add(int.Parse(mark.Groups[1].ValueSpan, CultureInfo.InvariantCulture) * 60
                    + double.Parse(mark.Groups[2].ValueSpan.ToString().Replace(':', '.'), CultureInfo.InvariantCulture));
                line = line[mark.Length..].TrimStart();
            }
            if (times.Count == 0 && Tag().Match(line) is { Success: true } tag)
            {
                // a positive offset shows the words sooner
                if (tag.Groups[1].Value.Equals("offset", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(tag.Groups[2].ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)) offset = ms / 1000;
                continue;
            }
            line = WordMark().Replace(line, "").Trim();
            if (times.Count == 0) plain.Add(new LyricLine(null, line));
            foreach (var time in times) timed.Add(new LyricLine(time, line));
        }
        if (timed.Count > 0) return timed.Select(l => l with { Time = Math.Max(0, l.Time!.Value - offset) }).OrderBy(l => l.Time).ToList();
        return plain.Any(l => l.Text.Length > 0) ? plain : [];
    }

    // the line sung at the time, -1 before the first
    public static int At(IReadOnlyList<LyricLine> lines, double time)
    {
        int low = 0, high = lines.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (lines[middle].Time <= time) low = middle + 1;
            else high = middle;
        }
        return low - 1;
    }

    // UTF-8 or marked UTF-16, else an old file in the Russian code page
    public static string Decode(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith([(byte)0xFF, (byte)0xFE])) return Encoding.Unicode.GetString(bytes.AsSpan(2));
        if (bytes.AsSpan().StartsWith([(byte)0xFE, (byte)0xFF])) return Encoding.BigEndianUnicode.GetString(bytes.AsSpan(2));
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetString(bytes);
        }
    }

    [GeneratedRegex(@"^\[(\d{1,3}):(\d{1,2}(?:[.:]\d{1,3})?)\]")]
    private static partial Regex TimeMark();

    [GeneratedRegex(@"^\[([A-Za-z#]+):(.*)\]$")]
    private static partial Regex Tag();

    [GeneratedRegex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>")]
    private static partial Regex WordMark();
}
