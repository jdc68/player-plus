using System.Globalization;

namespace PlayerPlus.Core.Playback;

public sealed record MediaFacts(
    double Duration,
    long? FileSize,
    string? VideoCodec,
    long? Width,
    long? Height,
    double? Fps,
    string? AudioCodec,
    string? SampleFormat,
    long? SampleRate,
    long? Channels)
{
    // "H.264 · 1920 × 1080 · 23.976 fps"
    public string? Video
    {
        get
        {
            if (string.IsNullOrEmpty(VideoCodec)) return null;
            var size = Width is > 0 && Height is > 0 ? $"{Width} × {Height}" : null;
            var fps = Fps is > 0 ? $"{Fps.Value.ToString("0.###", CultureInfo.InvariantCulture)} fps" : null;
            return Join(VideoName(VideoCodec), size, fps);
        }
    }

    // "AAC · 48 kHz · stereo", "FLAC · 24-bit · 96 kHz · stereo"
    public string? Audio
    {
        get
        {
            if (string.IsNullOrEmpty(AudioCodec)) return null;
            var codec = AudioCodec.ToLowerInvariant();
            var bits = AudioTags.IsLossless(codec) && AudioTags.Bits(codec, SampleFormat) is { } b ? $"{b}-bit" : null;
            var rate = SampleRate is > 0 ? $"{AudioTags.Kilohertz(SampleRate.Value)} kHz" : null;
            return Join(AudioTags.CodecName(codec), bits, rate, ChannelsName(Channels));
        }
    }

    // the whole file over its length, steady unlike mpv's running estimate
    public string? Bitrate
    {
        get
        {
            if (FileSize is not > 0 || Duration <= 0) return null;
            var bits = FileSize.Value * 8 / Duration;
            return bits >= 1_000_000
                ? $"{(bits / 1_000_000).ToString("0.#", CultureInfo.InvariantCulture)} Mbps"
                : $"{Math.Round(bits / 1000):0} kbps";
        }
    }

    public string? Length => Duration > 0 ? LengthOf(Duration) : null;

    public static string LengthOf(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t.Minutes}:{t:ss}";
    }

    private static string VideoName(string codec) => codec.ToLowerInvariant() switch
    {
        "h264" => "H.264",
        "hevc" => "HEVC",
        "av1" => "AV1",
        "vp8" => "VP8",
        "vp9" => "VP9",
        "mpeg4" => "MPEG-4",
        "mpeg2video" => "MPEG-2",
        "mpeg1video" => "MPEG-1",
        "wmv3" => "WMV",
        "prores" => "ProRes",
        "mjpeg" => "Motion JPEG",
        var other => other.ToUpperInvariant(),
    };

    private static string? ChannelsName(long? channels) => channels switch
    {
        1 => "mono",
        2 => "stereo",
        6 => "5.1",
        8 => "7.1",
        > 0 => $"{channels} channels",
        _ => null,
    };

    private static string? Join(params string?[] parts)
    {
        var text = string.Join(" · ", parts.Where(s => !string.IsNullOrWhiteSpace(s)));
        return text.Length > 0 ? text : null;
    }
}
