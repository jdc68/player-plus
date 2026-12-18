using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public class MediaFactsTests
{
    private static MediaFacts Facts(double duration = 0, long? size = null, string? video = null, long? w = null, long? h = null, double? fps = null,
        string? audio = null, string? format = null, long? rate = null, long? channels = null) =>
        new(duration, size, video, w, h, fps, audio, format, rate, channels);

    [Fact]
    public void Describes_the_video_stream() =>
        Assert.Equal("H.264 · 1920 × 1080 · 23.976 fps", Facts(video: "h264", w: 1920, h: 1080, fps: 23.976023).Video);

    [Fact]
    public void Leaves_out_what_is_unknown() =>
        Assert.Equal("HEVC", Facts(video: "hevc").Video);

    [Fact]
    public void No_video_stream_no_line() =>
        Assert.Null(Facts(audio: "mp3").Video);

    [Theory]
    [InlineData("aac", "floatp", 48000L, 2L, "AAC · 48 kHz · stereo")]
    [InlineData("flac", "s32", 96000L, 2L, "FLAC · 24-bit · 96 kHz · stereo")]
    [InlineData("eac3", null, 48000L, 6L, "E-AC-3 · 48 kHz · 5.1")]
    [InlineData("mp3", "s16p", 44100L, 1L, "MP3 · 44.1 kHz · mono")]
    public void Describes_the_audio_stream(string codec, string? format, long rate, long channels, string expected) =>
        Assert.Equal(expected, Facts(audio: codec, format: format, rate: rate, channels: channels).Audio);

    [Theory]
    [InlineData(5_000_000L, 160.0, "250 kbps")]
    [InlineData(1_500_000_000L, 5400.0, "2.2 Mbps")]
    public void Bitrate_is_the_whole_file_over_its_length(long size, double duration, string expected) =>
        Assert.Equal(expected, Facts(duration, size).Bitrate);

    [Fact]
    public void No_bitrate_without_a_length() =>
        Assert.Null(Facts(0, 1000).Bitrate);

    [Theory]
    [InlineData(5.4, "0:05")]
    [InlineData(150, "2:30")]
    [InlineData(3725, "1:02:05")]
    public void Length_reads_like_the_clock(double seconds, string expected) =>
        Assert.Equal(expected, MediaFacts.LengthOf(seconds));
}
