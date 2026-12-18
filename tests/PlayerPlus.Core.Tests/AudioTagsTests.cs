using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public sealed class AudioTagsTests
{
    [Theory]
    [InlineData("flac", "s32", 96000L, null, "FLAC 24/96")]
    [InlineData("flac", "s16", 44100L, null, "FLAC 16/44.1")]
    [InlineData("alac", "s32p", 48000L, null, "ALAC 24/48")]
    [InlineData("pcm_s16le", "s16", 44100L, null, "PCM 16/44.1")]
    [InlineData("pcm_s32le", "s32", 192000L, null, "PCM 32/192")]
    [InlineData("flac", "floatp", 88200L, null, "FLAC 88.2 kHz")]
    [InlineData("flac", null, null, null, "FLAC")]
    [InlineData("mp3", "floatp", 44100L, 320000L, "MP3 320 kbps")]
    [InlineData("mp3float", null, 44100L, 128400L, "MP3 128 kbps")]
    [InlineData("aac", "floatp", 44100L, null, "AAC")]
    [InlineData("opus", "float", 48000L, 160000L, "Opus 160 kbps")]
    [InlineData("dsd_lsbf_planar", "floatp", 352800L, null, "DSD64")]
    [InlineData("dsd_msbf", "floatp", 705600L, null, "DSD128")]
    [InlineData(null, null, null, null, null)]
    public void Labels_the_format(string? codec, string? sampleFormat, long? rate, long? bitrate, string? expected)
    {
        Assert.Equal(expected, AudioTags.FormatLabel(codec, sampleFormat, rate, bitrate));
    }

    [Theory]
    [InlineData("2024-03-01", "2024")]
    [InlineData("1999", "1999")]
    [InlineData("0000", null)]
    [InlineData("n/a", null)]
    [InlineData(null, null)]
    public void Takes_the_year_from_a_date(string? date, string? expected)
    {
        Assert.Equal(expected, AudioTags.YearOf(date));
    }

    [Fact]
    public void Details_leave_out_missing_parts()
    {
        Assert.Equal("Low Tides · 2024 · FLAC 24/96", new AudioTags("Song", "Band", "Low Tides", "2024", "FLAC 24/96").Details);
        Assert.Equal("MP3 320 kbps", new AudioTags("Song", null, null, null, "MP3 320 kbps").Details);
        Assert.Equal("", new AudioTags("Song", null, " ", null, null).Details);
    }

    [Theory]
    [InlineData("Ñëàâÿíå âîéíû", "Славяне войны")]
    [InlineData("Àðèÿ", "Ария")]
    [InlineData("DJ Ñìàø feat. John", "DJ Смаш feat. John")]
    [InlineData("¨ëêà", "Ёлка")]
    public void Reads_cp1251_tags_taken_for_latin1(string tag, string expected)
    {
        Assert.Equal(expected, AudioTags.FixEncoding(tag));
    }

    [Theory]
    [InlineData("Beyoncé")]
    [InlineData("Motörhead")]
    [InlineData("Björk Guðmundsdóttir")]
    [InlineData("Sigur Rós – Ágætis byrjun")]
    [InlineData("Славяне")]
    [InlineData("Plain title 2024")]
    [InlineData("")]
    public void Leaves_real_text_alone(string tag)
    {
        Assert.Equal(tag, AudioTags.FixEncoding(tag));
    }
}
