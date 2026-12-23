using System.Text;
using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public class LyricsTests
{
    [Fact]
    public void Lines_come_in_time_order_without_tags()
    {
        var lines = Lyrics.Parse("[ar:Someone]\r\n[00:12.50][01:02.5]Chorus\r\n[00:05]First\r\n[00:20.123]<00:20.12> Word <00:21.00>by word\r\n[00:30.00]\r\n");
        Assert.Equal([new(5, "First"), new(12.5, "Chorus"), new(20.123, "Word by word"), new(30, ""), new(62.5, "Chorus")], lines);
    }

    [Theory]
    [InlineData("+500", 9.5)]
    [InlineData("-500", 10.5)]
    public void Offset_moves_every_line(string offset, double time) =>
        Assert.Equal(time, Lyrics.Parse($"[00:10.00]Line\n[offset:{offset}]")[0].Time);

    [Fact]
    public void Text_without_times_is_kept_as_it_is()
    {
        Assert.Equal([new(null, "One"), new(null, ""), new(null, "Two")], Lyrics.Parse("[ti:Song]\nOne\n\nTwo"));
        Assert.Empty(Lyrics.Parse("[ti:Song]\n\n"));
    }

    [Theory]
    [InlineData(0, -1), InlineData(5, 0), InlineData(9.9, 0), InlineData(10, 1), InlineData(99, 2)]
    public void Finds_the_line_sung_now(double time, int index) =>
        Assert.Equal(index, Lyrics.At(Lyrics.Parse("[00:05]a\n[00:10]b\n[00:15]c"), time));

    [Fact]
    public void Old_russian_files_are_read()
    {
        const string text = "[00:01.00]Привет";
        Assert.Equal(text, Lyrics.Decode(CodePagesEncodingProvider.Instance.GetEncoding(1251)!.GetBytes(text)));
        Assert.Equal(text, Lyrics.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)]));
        Assert.Equal(text, Lyrics.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)]));
    }
}
