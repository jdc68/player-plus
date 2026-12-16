using PlayerPlus.Core.Formats;

namespace PlayerPlus.Core.Tests;

public class MediaFormatsTests
{
    [Theory]
    [InlineData("mp4"), InlineData("m4v"), InlineData("mkv"), InlineData("webm"), InlineData("mov"), InlineData("avi")]
    [InlineData("wmv"), InlineData("asf"), InlineData("flv"), InlineData("ts"), InlineData("m2ts"), InlineData("mts")]
    [InlineData("mpg"), InlineData("mpeg"), InlineData("vob"), InlineData("3gp"), InlineData("ogv")]
    public void Video(string ext) => Assert.Equal(MediaKind.Video, MediaFormats.KindOf($@"C:\m\clip.{ext}"));

    // ALAC comes in .m4a
    [Theory]
    [InlineData("mp3"), InlineData("aac"), InlineData("m4a"), InlineData("flac"), InlineData("opus"), InlineData("ogg")]
    [InlineData("oga"), InlineData("wav"), InlineData("aiff"), InlineData("aif"), InlineData("wma"), InlineData("ape")]
    [InlineData("wv"), InlineData("dsf"), InlineData("dff")]
    public void Audio(string ext) => Assert.Equal(MediaKind.Audio, MediaFormats.KindOf($@"C:\m\song.{ext}"));

    [Theory]
    [InlineData("srt"), InlineData("ass"), InlineData("ssa"), InlineData("vtt"), InlineData("sup"), InlineData("idx")]
    [InlineData("sub")]
    public void Subtitle(string ext) => Assert.Equal(MediaKind.Subtitle, MediaFormats.KindOf($@"C:\m\clip.{ext}"));

    [Theory]
    [InlineData("jpg"), InlineData("jpeg"), InlineData("jfif"), InlineData("png"), InlineData("gif"), InlineData("bmp")]
    [InlineData("webp"), InlineData("tif"), InlineData("tiff"), InlineData("ico"), InlineData("heic"), InlineData("heif")]
    [InlineData("avif"), InlineData("jxl"), InlineData("dng"), InlineData("cr2"), InlineData("cr3"), InlineData("nef")]
    [InlineData("arw"), InlineData("raf"), InlineData("orf")]
    public void Photo(string ext) => Assert.Equal(MediaKind.Photo, MediaFormats.KindOf($@"C:\m\shot.{ext}"));

    [Theory]
    [InlineData(@"C:\m\IMG_0001.JPG", MediaKind.Photo)]
    [InlineData(@"C:\m\Movie.MkV", MediaKind.Video)]
    [InlineData(@"C:\m.mp4\notes", MediaKind.Unknown)]
    [InlineData(@"C:\m\notes.txt", MediaKind.Unknown)]
    [InlineData(@"C:\m\image.psd", MediaKind.Unknown)]
    [InlineData(@"C:\m\drawing.svg", MediaKind.Unknown)]
    [InlineData(@"C:\m\.mp3", MediaKind.Audio)]
    [InlineData("", MediaKind.Unknown)]
    public void Kind_comes_from_the_last_extension_only(string path, MediaKind expected) =>
        Assert.Equal(expected, MediaFormats.KindOf(path));

    [Fact]
    public void Table_has_every_kind()
    {
        foreach (var kind in new[] { MediaKind.Photo, MediaKind.Video, MediaKind.Audio, MediaKind.Subtitle })
            Assert.Contains(kind, MediaFormats.Extensions.Values);
        Assert.All(MediaFormats.Extensions.Keys, ext => Assert.Matches("^\\.[a-z0-9]+$", ext));
    }
}
