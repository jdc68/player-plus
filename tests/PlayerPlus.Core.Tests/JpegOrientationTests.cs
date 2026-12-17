using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPlus.Imaging;

namespace PlayerPlus.Core.Tests;

public sealed class JpegOrientationTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("pp-rotate-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Theory]
    [InlineData(1, 1, 6)]
    [InlineData(6, 1, 3)]
    [InlineData(3, 1, 8)]
    [InlineData(8, 1, 1)]
    [InlineData(1, -1, 8)]
    [InlineData(6, -1, 1)]
    [InlineData(1, 2, 3)]
    [InlineData(2, 1, 7)]
    [InlineData(7, 1, 4)]
    [InlineData(5, -1, 4)]
    public void Turns_compose(int from, int turns, int to)
    {
        Assert.Equal((PhotoOrientation)to, ((PhotoOrientation)from).Rotated(turns));
    }

    [Fact]
    public void Four_turns_change_nothing()
    {
        foreach (var o in Enum.GetValues<PhotoOrientation>())
        {
            Assert.Equal(o, o.Rotated(4));
            Assert.Equal(o, o.Rotated(1).Rotated(-1));
        }
    }

    [Fact]
    public void Existing_tag_is_changed_in_place()
    {
        var path = Jpeg("tagged.jpg", orientation: 1);
        var before = File.ReadAllBytes(path);
        Assert.True(JpegOrientation.Write(path, PhotoOrientation.Rotate90));
        var after = File.ReadAllBytes(path);

        Assert.Equal(before.Length, after.Length);
        Assert.InRange(before.Zip(after).Count(p => p.First != p.Second), 1, 2);
        Assert.Equal(PhotoOrientation.Rotate90, Read(path));
    }

    [Fact]
    public void Photo_without_exif_gets_a_block()
    {
        var path = Jpeg("bare.jpg");
        var before = File.ReadAllBytes(path);
        Assert.True(JpegOrientation.Write(path, PhotoOrientation.Rotate270));

        Assert.Equal(PhotoOrientation.Rotate270, Read(path));
        Assert.Equal(before.Length + 36, new FileInfo(path).Length);
        AssertPixelsUntouched(before, File.ReadAllBytes(path));
        // JFIF keeps its APP0 first
        var after = File.ReadAllBytes(path);
        Assert.Equal(before.AsSpan(0, 4).ToArray(), after.AsSpan(0, 4).ToArray());
    }

    [Fact]
    public void Exif_without_the_tag_keeps_the_rest()
    {
        var path = Jpeg("camera.jpg", model: "Test camera", thumbnail: true);
        var before = File.ReadAllBytes(path);
        Assert.True(JpegOrientation.Write(path, PhotoOrientation.Rotate180));

        Assert.Equal(PhotoOrientation.Rotate180, Read(path));
        // a new IFD0 with the tag, the old one left behind
        Assert.InRange(new FileInfo(path).Length - before.Length, 2 + 2 * 12 + 4, 2 + 2 + 8 * 12 + 4);
        AssertPixelsUntouched(before, File.ReadAllBytes(path));
        Assert.Equal("Test camera", Query(path, "/app1/ifd/{ushort=272}"));
        using var photo = PhotoSource.Open(path);
        Assert.NotNull(photo.Thumbnail());
    }

    [Fact]
    public void Turning_twice_and_back_reads_right()
    {
        var path = Jpeg("twice.jpg", model: "Test camera");
        Assert.True(JpegOrientation.Write(path, PhotoOrientation.Rotate90));
        Assert.True(JpegOrientation.Write(path, PhotoOrientation.Normal));
        Assert.Equal(PhotoOrientation.Normal, Read(path));
        Assert.False(JpegOrientation.Write(path, PhotoOrientation.Normal));
    }

    [Fact]
    public void Xmp_copy_follows()
    {
        var path = Jpeg("xmp.jpg", orientation: 1, xmp: "1");
        Assert.True(JpegOrientation.Write(path, PhotoOrientation.Rotate90));
        Assert.Equal(PhotoOrientation.Rotate90, Read(path));
        Assert.Equal("6", Query(path, "/xmp/tiff:Orientation")?.ToString());
    }

    [Fact]
    public void Same_orientation_leaves_the_file_alone()
    {
        var path = Jpeg("same.jpg", orientation: 3);
        var written = File.GetLastWriteTimeUtc(path);
        Assert.False(JpegOrientation.Write(path, PhotoOrientation.Rotate180));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        var bare = Jpeg("bare-normal.jpg");
        var before = File.ReadAllBytes(bare);
        Assert.False(JpegOrientation.Write(bare, PhotoOrientation.Normal));
        Assert.Equal(before, File.ReadAllBytes(bare));
    }

    [Fact]
    public void Not_a_jpeg_throws_and_stays()
    {
        var path = Path.Combine(dir, "fake.jpg");
        File.WriteAllBytes(path, [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4]);
        Assert.Throws<InvalidDataException>(() => JpegOrientation.Write(path, PhotoOrientation.Rotate90));
        Assert.Equal([0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4], File.ReadAllBytes(path));
    }

    [Fact]
    public void Copy_is_turned_and_the_original_stays()
    {
        var path = Jpeg("orig.jpg", orientation: 1, model: "Test camera");
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 5, 1, 12, 0, 0, DateTimeKind.Utc));
        var before = File.ReadAllBytes(path);

        var copy = JpegOrientation.WriteCopy(path, PhotoOrientation.Rotate90);

        Assert.Equal(Path.Combine(dir, "orig (rotated).jpg"), copy);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(PhotoOrientation.Normal, Read(path));
        Assert.Equal(PhotoOrientation.Rotate90, Read(copy));
        AssertPixelsUntouched(before, File.ReadAllBytes(copy));
        Assert.Equal("Test camera", Query(copy, "/app1/ifd/{ushort=272}"));
        Assert.Equal(File.GetLastWriteTimeUtc(path), File.GetLastWriteTimeUtc(copy));
    }

    [Fact]
    public void Copy_never_overwrites()
    {
        var path = Jpeg("pic.JPG");
        var taken = Path.Combine(dir, "pic (rotated).JPG");
        File.WriteAllBytes(taken, [1, 2, 3]);

        var copy = JpegOrientation.WriteCopy(path, PhotoOrientation.Rotate270);
        var again = JpegOrientation.WriteCopy(path, PhotoOrientation.Rotate270);

        Assert.Equal(Path.Combine(dir, "pic (rotated 2).JPG"), copy);
        Assert.Equal(Path.Combine(dir, "pic (rotated 3).JPG"), again);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(taken));
        Assert.Equal(PhotoOrientation.Rotate270, Read(copy));
    }

    [Fact]
    public void Broken_photo_leaves_no_copy()
    {
        var path = Path.Combine(dir, "fake.jpg");
        File.WriteAllBytes(path, [0x89, 0x50, 0x4E, 0x47]);
        Assert.Throws<InvalidDataException>(() => JpegOrientation.WriteCopy(path, PhotoOrientation.Rotate90));
        Assert.Single(Directory.GetFiles(dir));
    }

    [Fact]
    public void Png_named_jpg_is_seen()
    {
        var fake = Path.Combine(dir, "latest.jpg");
        File.WriteAllBytes(fake, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var empty = Path.Combine(dir, "empty.jpg");
        File.WriteAllBytes(empty, []);

        Assert.False(JpegOrientation.HoldsJpeg(fake));
        Assert.False(JpegOrientation.HoldsJpeg(empty));
        Assert.True(JpegOrientation.HoldsJpeg(Jpeg("real.jpg")));
    }

    [Theory]
    [InlineData("a.JPG", true)]
    [InlineData("a.jpeg", true)]
    [InlineData("a.jfif", true)]
    [InlineData("a.png", false)]
    [InlineData("a.heic", false)]
    public void Only_jpeg_is_written(string name, bool can)
    {
        Assert.Equal(can, JpegOrientation.CanWrite(name));
    }

    private static PhotoOrientation Read(string path)
    {
        using var photo = PhotoSource.Open(path);
        return photo.Orientation;
    }

    private static object? Query(string path, string query)
    {
        using var file = File.OpenRead(path);
        var frame = BitmapDecoder.Create(file, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        return ((BitmapMetadata)frame.Metadata).GetQuery(query);
    }

    // the compressed image from the start of scan to the end is the same bytes
    private static void AssertPixelsUntouched(byte[] before, byte[] after)
    {
        var tail = before.Length - StartOfScan(before);
        Assert.True(tail > 0);
        Assert.True(before.AsSpan(before.Length - tail).SequenceEqual(after.AsSpan(after.Length - tail)));
        Assert.Equal(StartOfScan(after), after.Length - tail);
    }

    private static int StartOfScan(byte[] jpeg)
    {
        var pos = 2;
        while (jpeg[pos + 1] != 0xDA) pos += 2 + (jpeg[pos + 2] << 8 | jpeg[pos + 3]);
        return pos;
    }

    private string Jpeg(string name, ushort orientation = 0, string? model = null, bool thumbnail = false, string? xmp = null)
    {
        var pixels = new byte[64 * 4 * 48];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i * 7);
        var source = BitmapSource.Create(64, 48, 96, 96, PixelFormats.Bgr32, null, pixels, 64 * 4);
        BitmapMetadata? meta = null;
        if (orientation != 0 || model != null || xmp != null)
        {
            meta = new BitmapMetadata("jpg");
            if (orientation != 0) meta.SetQuery("/app1/ifd/{ushort=274}", orientation);
            if (model != null) meta.SetQuery("/app1/ifd/{ushort=272}", model);
            if (xmp != null) meta.SetQuery("/xmp/tiff:Orientation", xmp);
        }
        BitmapSource? thumb = thumbnail ? BitmapSource.Create(16, 12, 96, 96, PixelFormats.Bgr32, null, new byte[16 * 4 * 12], 16 * 4) : null;
        var encoder = new JpegBitmapEncoder { QualityLevel = 90 };
        encoder.Frames.Add(BitmapFrame.Create(source, thumb, meta, null));
        var path = Path.Combine(dir, name);
        using (var file = File.Create(path)) encoder.Save(file);
        return path;
    }
}
