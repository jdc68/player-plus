using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public sealed class PlaybackSpeedTests
{
    [Theory]
    [InlineData(1, 1, 1.25)]
    [InlineData(1, -1, 0.75)]
    [InlineData(2, 1, 2)]
    [InlineData(0.25, -1, 0.25)]
    [InlineData(1.1, 1, 1.25)]
    [InlineData(1.1, -1, 1)]
    [InlineData(1.3, -1, 1.25)]
    [InlineData(3, -1, 2)]
    public void Steps_on_a_quarter_grid(double current, int direction, double expected)
    {
        Assert.Equal(expected, PlaybackSpeed.Step(current, direction), 6);
    }

    [Theory]
    [InlineData(1, "1×")]
    [InlineData(1.25, "1.25×")]
    [InlineData(0.5, "0.5×")]
    [InlineData(2, "2×")]
    public void Labels_without_trailing_zeros(double speed, string label)
    {
        Assert.Equal(label, PlaybackSpeed.Label(speed));
    }
}
