using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public sealed class TracksTests
{
    [Theory]
    [InlineData("eng", "English")]
    [InlineData("rus", "Russian")]
    [InlineData("en", "English")]
    [InlineData("ger", "German")]
    [InlineData("deu", "German")]
    [InlineData("fre", "French")]
    [InlineData("pt-BR", "Portuguese")]
    [InlineData("qqq", "qqq")]
    public void Codes_become_names(string code, string name)
    {
        Assert.Equal(name, Tracks.LanguageName(code));
    }

    [Theory]
    [InlineData("eng", null, false, "English")]
    [InlineData("eng", "SDH", false, "English · SDH")]
    [InlineData("eng", "English", false, "English")]
    [InlineData(null, "Commentary", false, "Commentary")]
    [InlineData(null, null, false, "Track 3")]
    [InlineData("rus", null, true, "Russian (file)")]
    public void Labels_say_what_the_file_says(string? lang, string? title, bool external, string label)
    {
        Assert.Equal(label, new MediaTrack(3, TrackKind.Subtitle, lang, title, external, false).Label);
    }

    [Fact]
    public void Remembered_language_wins_then_the_first_track()
    {
        MediaTrack[] tracks =
        [
            new(1, TrackKind.Audio, "eng", null, false, true),
            new(2, TrackKind.Audio, "rus", null, false, false),
            new(1, TrackKind.Subtitle, "eng", null, false, false),
            new(2, TrackKind.Subtitle, "ger", null, false, false),
        ];
        Assert.Equal(2, Tracks.Pick(tracks, TrackKind.Audio, "ru")!.Id);
        Assert.Equal(2, Tracks.Pick(tracks, TrackKind.Subtitle, "deu")!.Id);
        Assert.Equal(1, Tracks.Pick(tracks, TrackKind.Subtitle, "fra")!.Id);
        Assert.Equal(1, Tracks.Pick(tracks, TrackKind.Subtitle, null)!.Id);
        Assert.Null(Tracks.Pick(tracks, TrackKind.Video, null));
    }
}
