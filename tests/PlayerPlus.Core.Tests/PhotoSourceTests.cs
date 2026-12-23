using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPlus.Imaging;

namespace PlayerPlus.Core.Tests;

public sealed class PhotoSourceTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("pp-photo-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Fact]
    public void Reads_size_and_orientation()
    {
        var path = Jpeg("turned.jpg", 600, 400, orientation: 6);
        using var photo = PhotoSource.Open(path);
        Assert.Equal(600, photo.Width);
        Assert.Equal(400, photo.Height);
        Assert.Equal(PhotoOrientation.Rotate90, photo.Orientation);
        Assert.True(photo.IsOpaque);
    }

    [Fact]
    public void No_orientation_tag_is_normal()
    {
        using var photo = PhotoSource.Open(Jpeg("plain.jpg", 64, 48));
        Assert.Equal(PhotoOrientation.Normal, photo.Orientation);
    }

    [Theory]
    [InlineData(6000, 4000, 1, 1920, 1080, 1620, 1080)]
    [InlineData(6000, 4000, 6, 1920, 1080, 1080, 720)]
    [InlineData(800, 600, 1, 1920, 1080, 800, 600)]
    [InlineData(20000, 5000, 1, 3840, 2160, 3840, 960)]
    public void Fit_size_keeps_shape_and_never_grows(int w, int h, int orientation, int maxW, int maxH, int fitW, int fitH)
    {
        Assert.Equal((fitW, fitH), PhotoSource.FitSize(w, h, (PhotoOrientation)orientation, maxW, maxH));
    }

    [Theory]
    [InlineData(1, false, 0)]
    [InlineData(2, true, 0)]
    [InlineData(3, false, 180)]
    [InlineData(4, true, 180)]
    [InlineData(5, true, 270)]
    [InlineData(6, false, 90)]
    [InlineData(7, true, 90)]
    [InlineData(8, false, 270)]
    public void Orientation_is_a_mirror_then_a_turn(int orientation, bool flip, int angle)
    {
        Assert.Equal((flip, angle), ((PhotoOrientation)orientation).Transform());
    }

    [Fact]
    public void Scaled_copy_keeps_the_picture()
    {
        using var photo = PhotoSource.Open(Jpeg("halves.jpg", 800, 400));
        var (w, h) = PhotoSource.FitSize(photo.Width, photo.Height, photo.Orientation, 200, 200);
        Assert.Equal((200, 100), (w, h));
        var pixels = Copy(photo, w, h);
        AssertNear(Red, Pixel(pixels, w, 10, 50));
        AssertNear(Blue, Pixel(pixels, w, 190, 50));
    }

    [Fact]
    public void Svg_is_drawn_at_the_asked_size()
    {
        using var photo = PhotoSource.Open(Svg("wide.svg", "red"));
        Assert.Equal((4096, 2048), (photo.Width, photo.Height));
        var pixels = Copy(photo, 100, 50);
        AssertNear(Red, Pixel(pixels, 100, 50, 25));
        Assert.Equal(0, pixels[3]);
    }

    [Fact]
    public void Dark_svg_gets_a_light_background()
    {
        using var photo = PhotoSource.Open(Svg("icon.svg", "black"));
        var pixels = Copy(photo, 100, 50);
        AssertNear([0, 0, 0], Pixel(pixels, 100, 50, 25));
        AssertNear([242, 242, 242], Pixel(pixels, 100, 1, 1));
    }

    [Fact]
    public void Broken_svg_is_a_broken_file()
    {
        var path = Path.Combine(dir, "broken.svg");
        File.WriteAllText(path, "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect");
        Assert.Throws<InvalidDataException>(() => PhotoSource.Open(path));
    }

    // Windows here may lack the extension; either decoder must open it
    [Fact]
    public void Jpeg_xl_opens()
    {
        var path = Path.Combine(dir, "red.jxl");
        using (var red = new ImageMagick.MagickImage(ImageMagick.MagickColors.Red, 80, 40)) red.Write(path, ImageMagick.MagickFormat.Jxl);
        using var photo = PhotoSource.Open(path);
        Assert.Equal((80, 40), (photo.Width, photo.Height));
        AssertNear(Red, Pixel(Copy(photo, 40, 20), 40, 20, 10));
    }

    private string Svg(string name, string fill)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 20 10\"><rect x=\"4\" y=\"2\" width=\"12\" height=\"6\" fill=\"{fill}\"/></svg>");
        return path;
    }

    [Fact]
    public void Full_size_copy_works()
    {
        using var photo = PhotoSource.Open(Jpeg("full.jpg", 300, 200));
        var pixels = Copy(photo, 300, 200);
        AssertNear(Red, Pixel(pixels, 300, 5, 100));
        AssertNear(Blue, Pixel(pixels, 300, 295, 100));
    }

    [Fact]
    public void Png_keeps_transparency()
    {
        var path = Path.Combine(dir, "alpha.png");
        var pixels = new byte[4 * 4 * 4];
        // left half opaque red, right half clear
        for (var y = 0; y < 4; y++)
        for (var x = 0; x < 2; x++)
            pixels.AsSpan((y * 4 + x) * 4, 4).SetBlock([0, 0, 255, 255]);
        Save(new PngBitmapEncoder(), BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, pixels, 16), path);

        using var photo = PhotoSource.Open(path);
        Assert.False(photo.IsOpaque);
        var copy = Copy(photo, 4, 4);
        Assert.Equal(255, Pixel(copy, 4, 0, 0)[3]);
        Assert.Equal(0, Pixel(copy, 4, 3, 0)[3]);
    }

    [Fact]
    public void The_file_is_not_locked()
    {
        var path = Jpeg("free.jpg", 300, 200);
        using var photo = PhotoSource.Open(path);
        File.Move(path, path + ".moved");
        Copy(photo, 150, 100);
        File.Delete(path + ".moved");
    }

    [Fact]
    public void Thumbnail_is_cropped_to_the_photo_shape()
    {
        var path = Jpeg("thumb.jpg", 600, 400, thumbnail: (160, 120));
        using var photo = PhotoSource.Open(path);
        var thumb = photo.Thumbnail();
        Assert.NotNull(thumb);
        Assert.Equal(160, thumb.Width);
        Assert.InRange(thumb.Height, 106, 107);
    }

    [Fact]
    public void Opens_from_memory()
    {
        using var photo = PhotoSource.Open(File.ReadAllBytes(Jpeg("memory.jpg", 120, 80, orientation: 3)));
        Assert.Equal((120, 80), (photo.Width, photo.Height));
        Assert.Equal(PhotoOrientation.Rotate180, photo.Orientation);
    }

    [Fact]
    public void No_thumbnail_gives_null()
    {
        using var photo = PhotoSource.Open(Jpeg("bare.jpg", 64, 48));
        Assert.Null(photo.Thumbnail());
    }

    [Fact]
    public void Broken_and_empty_files_throw()
    {
        var broken = Path.Combine(dir, "broken.jpg");
        File.WriteAllBytes(broken, [0xFF, 0xD8, 0xFF, 0x00, 1, 2, 3]);
        Assert.Throws<COMException>(() => PhotoSource.Open(broken));
        var empty = Path.Combine(dir, "empty.jpg");
        File.WriteAllBytes(empty, []);
        Assert.Throws<InvalidDataException>(() => PhotoSource.Open(empty));
    }

    private static readonly byte[] Red = [0, 0, 255];
    private static readonly byte[] Blue = [255, 0, 0];

    private static byte[] Copy(PhotoSource photo, int w, int h)
    {
        var pixels = new byte[w * 4 * h];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            photo.CopyPixels(w, h, pin.AddrOfPinnedObject(), w * 4, pixels.Length);
        }
        finally
        {
            pin.Free();
        }
        return pixels;
    }

    private static byte[] Pixel(byte[] pixels, int width, int x, int y) => pixels.AsSpan((y * width + x) * 4, 4).ToArray();

    private static void AssertNear(byte[] bgr, byte[] actual)
    {
        for (var i = 0; i < 3; i++) Assert.InRange(actual[i], Math.Max(0, bgr[i] - 24), Math.Min(255, bgr[i] + 24));
    }

    // left half red, right half blue
    private string Jpeg(string name, int w, int h, ushort orientation = 0, (int W, int H)? thumbnail = null)
    {
        var source = Halves(w, h);
        BitmapMetadata? meta = null;
        if (orientation != 0)
        {
            meta = new BitmapMetadata("jpg");
            meta.SetQuery("/app1/ifd/{ushort=274}", orientation);
        }
        BitmapSource? thumb = thumbnail is { } t ? Letterboxed(t.W, t.H, w, h) : null;
        var path = Path.Combine(dir, name);
        Save(new JpegBitmapEncoder { QualityLevel = 95 }, source, path, thumb, meta);
        return path;
    }

    private static BitmapSource Halves(int w, int h)
    {
        var pixels = new byte[w * 4 * h];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
            pixels.AsSpan((y * w + x) * 4, 4).SetBlock(x < w / 2 ? [0, 0, 255, 255] : [255, 0, 0, 255]);
        return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
    }

    // the photo squeezed into the thumbnail box with black bars, as cameras do
    private static BitmapSource Letterboxed(int tw, int th, int w, int h)
    {
        var pixels = new byte[tw * 4 * th];
        var inner = (int)Math.Round((double)tw * h / w);
        var top = (th - inner) / 2;
        for (var y = top; y < top + inner; y++)
        for (var x = 0; x < tw; x++)
            pixels.AsSpan((y * tw + x) * 4, 4).SetBlock([200, 200, 200, 255]);
        return BitmapSource.Create(tw, th, 96, 96, PixelFormats.Bgr32, null, pixels, tw * 4);
    }

    private static void Save(BitmapEncoder encoder, BitmapSource source, string path, BitmapSource? thumb = null, BitmapMetadata? meta = null)
    {
        encoder.Frames.Add(BitmapFrame.Create(source, thumb, meta, null));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}

internal static class SpanBlocks
{
    public static void SetBlock(this Span<byte> target, ReadOnlySpan<byte> value) => value.CopyTo(target);
}
