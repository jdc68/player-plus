using PlayerPlus.Core.Formats;

namespace PlayerPlus.Core.Tests;

public sealed class TimeInputTests
{
    [Theory]
    [InlineData("0", 0)]
    [InlineData("83", 83)]
    [InlineData("1:23", 83)]
    [InlineData("01:23", 83)]
    [InlineData(" 1:23 ", 83)]
    [InlineData("90:00", 5400)]
    [InlineData("1:02:03", 3723)]
    [InlineData("1:23.5", 83.5)]
    [InlineData("1:23,5", 83.5)]
    [InlineData("12.25", 12.25)]
    [InlineData("0:0:7", 7)]
    public void Reads_a_time(string text, double expected)
    {
        Assert.True(TimeInput.TryParse(text, out var seconds));
        Assert.Equal(expected, seconds, 3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("abc")]
    [InlineData("1:60")]
    [InlineData("1:75:00")]
    [InlineData("1:2:3:4")]
    [InlineData("1::2")]
    [InlineData(":30")]
    [InlineData("1:")]
    [InlineData("-5")]
    [InlineData("+5")]
    [InlineData("1.5:30")]
    [InlineData("1e3")]
    [InlineData("1:2a")]
    public void Rejects_what_is_not_a_time(string? text)
    {
        Assert.False(TimeInput.TryParse(text, out _));
    }
}
