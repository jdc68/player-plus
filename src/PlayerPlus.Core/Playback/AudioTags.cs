using System.Globalization;

namespace PlayerPlus.Core.Playback;

public sealed record AudioTags(string Title, string? Artist, string? Album, string? Year, string? Format)
{
    // album · year · format, the parts there are
    public string Details => string.Join(" · ", new[] { Album, Year, Format }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public static string? YearOf(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year > 0
            ? date[..4]
            : null;

    // FLAC 24/96 for lossless, MP3 320 kbps for the rest
    public static string? FormatLabel(string? codec, string? sampleFormat, long? sampleRate, long? bitrate)
    {
        if (string.IsNullOrEmpty(codec)) return null;
        codec = codec.ToLowerInvariant();
        if (codec.StartsWith("dsd", StringComparison.Ordinal))
            return sampleRate is > 0 ? $"DSD{sampleRate.Value * 8 / 44100}" : "DSD";

        var name = CodecName(codec);
        if (!IsLossless(codec))
            return bitrate is > 0 ? $"{name} {(bitrate.Value + 500) / 1000} kbps" : name;

        var rate = sampleRate is > 0 ? Kilohertz(sampleRate.Value) : null;
        var bits = Bits(codec, sampleFormat);
        return (bits, rate) switch
        {
            ({ } b, { } r) => $"{name} {b}/{r}",
            (null, { } r) => $"{name} {r} kHz",
            _ => name,
        };
    }

    private static bool IsLossless(string codec) =>
        codec is "flac" or "alac" or "ape" or "wavpack" or "tta" or "wmalossless" or "mlp" or "truehd" || codec.StartsWith("pcm_", StringComparison.Ordinal);

    private static string CodecName(string codec) => codec switch
    {
        "mp3" or "mp3float" => "MP3",
        "aac" or "aac_latm" => "AAC",
        "opus" => "Opus",
        "vorbis" => "Vorbis",
        "wmav1" or "wmav2" or "wmapro" => "WMA",
        "wmalossless" => "WMA Lossless",
        "wavpack" => "WavPack",
        "ac3" => "AC-3",
        "eac3" => "E-AC-3",
        _ when codec.StartsWith("pcm_", StringComparison.Ordinal) => "PCM",
        _ => codec.ToUpperInvariant(),
    };

    // a 24-bit file decodes to 32-bit samples
    private static int? Bits(string codec, string? sampleFormat) => sampleFormat?.TrimEnd('p') switch
    {
        "u8" => 8,
        "s16" => 16,
        "s32" => codec.Contains("32", StringComparison.Ordinal) ? 32 : 24,
        _ => null,
    };

    private static string Kilohertz(long rate) =>
        (rate / 1000.0).ToString(rate % 1000 == 0 ? "0" : "0.#", CultureInfo.InvariantCulture);
}
