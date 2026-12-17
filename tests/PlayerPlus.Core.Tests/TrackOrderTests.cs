using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public sealed class TrackOrderTests
{
    [Theory]
    [InlineData(RepeatMode.Off, RepeatMode.All)]
    [InlineData(RepeatMode.All, RepeatMode.One)]
    [InlineData(RepeatMode.One, RepeatMode.Off)]
    public void Repeat_cycles(RepeatMode from, RepeatMode to)
    {
        Assert.Equal(to, TrackOrder.NextRepeat(from));
    }

    [Theory]
    [InlineData(5, 1, 1, false, 2)]
    [InlineData(5, 4, 1, false, -1)]
    [InlineData(5, 4, 1, true, 0)]
    [InlineData(5, 0, -1, false, -1)]
    [InlineData(5, 0, -1, true, 4)]
    [InlineData(5, -1, 1, false, 0)]
    [InlineData(5, -1, -1, false, 4)]
    [InlineData(1, 0, 1, true, 0)]
    [InlineData(0, 0, 1, true, -1)]
    public void Steps_and_wraps_only_when_asked(int count, int current, int step, bool wrap, int expected)
    {
        Assert.Equal(expected, TrackOrder.Step(count, current, step, wrap));
    }

    [Fact]
    public void Shuffle_keeps_every_track_once_and_starts_with_the_current()
    {
        var tracks = Enumerable.Range(1, 20).Select(i => $@"C:\m\{i:00}.mp3").ToList();
        var order = TrackOrder.Shuffle(tracks, @"C:\M\07.MP3", new Random(3));
        Assert.Equal(@"C:\m\07.mp3", order[0]);
        Assert.Equal(tracks.OrderBy(t => t), order.OrderBy(t => t));
        Assert.NotEqual(tracks, order);
    }
}
