using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public sealed class VideoShapeTests
{
    [Fact]
    public void Aspect_goes_round_and_back_to_the_file()
    {
        string? aspect = null;
        var seen = new List<string>();
        for (var i = 0; i < VideoShape.Aspects.Count; i++)
        {
            aspect = VideoShape.NextAspect(aspect);
            seen.Add(VideoShape.AspectLabel(aspect));
        }
        Assert.Equal(["16:9", "4:3", "21:9", "1:1", "9:16", "Auto"], seen);
    }

    [Fact]
    public void Unknown_aspect_goes_back_to_the_file() => Assert.Null(VideoShape.NextAspect("5:4"));

    [Theory]
    [InlineData(0, 90)]
    [InlineData(90, 180)]
    [InlineData(270, 0)]
    [InlineData(-90, 0)]
    [InlineData(100, 180)]
    public void Rotation_turns_a_quarter(int from, int to) => Assert.Equal(to, VideoShape.NextRotation(from));
}
