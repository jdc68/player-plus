using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPlus.Imaging;

namespace PlayerPlus.Core.Tests;

public sealed class PhotoRotationTests : IDisposable
{
    private const int W = 40, H = 24;
    private static readonly Guid HeifContainer = new("e1e62521-6787-405b-a339-500715b5763f");

    private readonly string dir = Directory.CreateTempSubdirectory("pp-turn-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Png_turns_without_loss(int orientation)
    {
        var o = (PhotoOrientation)orientation;
        var source = Pattern(alpha: true);
        var turned = PhotoRotation.Rotated(Encode(new PngBitmapEncoder(), source), o);

        var back = Decode(turned);
        Assert.Equal(Expected(Pixels(source), W, H, o), Pixels(back));
        using var photo = PhotoSource.Open(turned);
        Assert.Equal(PhotoOrientation.Normal, photo.Orientation);
    }

    [Fact]
    public void Tiff_keeps_its_tags_and_drops_the_turn()
    {
        var meta = new BitmapMetadata("tiff");
        meta.SetQuery("/ifd/{ushort=274}", (ushort)6);
        meta.SetQuery("/ifd/{ushort=271}", "Test maker");
        var source = Pattern(alpha: false);
        var file = Encode(new TiffBitmapEncoder(), source, meta);
        using (var before = PhotoSource.Open(file)) Assert.Equal(PhotoOrientation.Rotate90, before.Orientation);

        // the view turns it right once more: stored 6 plus a quarter turn
        var turned = PhotoRotation.Rotated(file, PhotoOrientation.Rotate180);

        var frame = Frame(turned);
        Assert.Equal(Expected(Pixels(source), W, H, PhotoOrientation.Rotate180), Pixels(frame));
        Assert.Equal("Test maker", ((BitmapMetadata)frame.Metadata).GetQuery("/ifd/{ushort=271}"));
        using var photo = PhotoSource.Open(turned);
        Assert.Equal(PhotoOrientation.Normal, photo.Orientation);
    }

    [Fact]
    public void Color_profile_stays()
    {
        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"spool\drivers\color\sRGB Color Space Profile.icm");
        var source = Pattern(alpha: false);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source, null, null, [new ColorContext(new Uri(profile))]));
        using var stream = new MemoryStream();
        encoder.Save(stream);

        var turned = PhotoRotation.Rotated(stream.ToArray(), PhotoOrientation.Rotate90);

        Assert.NotNull(Frame(turned).ColorContexts);
        Assert.Single(Frame(turned).ColorContexts);
    }

    [Fact]
    public void Gif_keeps_its_palette()
    {
        var palette = new BitmapPalette([Colors.Black, Colors.Red, Colors.Lime, Colors.Blue]);
        var indices = new byte[W * H];
        for (var i = 0; i < indices.Length; i++) indices[i] = (byte)(i * 7 % 4);
        var source = BitmapSource.Create(W, H, 96, 96, PixelFormats.Indexed8, palette, indices, W);

        var turned = PhotoRotation.Rotated(Encode(new GifBitmapEncoder(), source), PhotoOrientation.Rotate270);

        Assert.Equal(Expected(Pixels(source), W, H, PhotoOrientation.Rotate270), Pixels(Decode(turned)));
    }

    [Fact]
    public void Bmp_turns_without_loss()
    {
        var source = Pattern(alpha: false);
        var turned = PhotoRotation.Rotated(Encode(new BmpBitmapEncoder(), source), PhotoOrientation.Transverse);
        Assert.Equal(Expected(Pixels(source), W, H, PhotoOrientation.Transverse), Pixels(Decode(turned)));
    }

    [Fact]
    public void Heic_is_lossy_and_turns()
    {
        BitmapEncoder encoder;
        try
        {
            encoder = BitmapEncoder.Create(HeifContainer);
        }
        catch (NotSupportedException)
        {
            // no HEVC encoder on this machine
            return;
        }
        var path = Path.Combine(dir, "shot.heic");
        File.WriteAllBytes(path, Encode(encoder, Pattern(alpha: false, width: 64, height: 32)));

        var plan = PhotoRotation.Plan(path);
        Assert.Equal(RotationSave.Lossy, plan.Kind);
        Assert.Equal("HEIC", plan.Format);

        var copy = PhotoRotation.Save(path, PhotoOrientation.Rotate90, copy: true);
        Assert.Equal(Path.Combine(dir, "shot (rotated).heic"), copy);
        using var photo = PhotoSource.Open(copy);
        Assert.Equal((32, 64), (photo.Width, photo.Height));
    }

    [Fact]
    public void Png_named_jpg_is_written_as_png()
    {
        var path = Path.Combine(dir, "latest.jpg");
        var source = Pattern(alpha: true);
        File.WriteAllBytes(path, Encode(new PngBitmapEncoder(), source));

        var plan = PhotoRotation.Plan(path);
        Assert.Equal(new RotationPlan(RotationSave.Lossless, "PNG", ".png"), plan);

        var copy = PhotoRotation.Save(path, PhotoOrientation.Rotate90, copy: true);
        Assert.Equal(Path.Combine(dir, "latest (rotated).png"), copy);
        Assert.Equal(Expected(Pixels(source), W, H, PhotoOrientation.Rotate90), Pixels(Decode(File.ReadAllBytes(copy))));

        Assert.Equal(path, PhotoRotation.Save(path, PhotoOrientation.Rotate90, copy: false));
        Assert.Equal(File.ReadAllBytes(copy), File.ReadAllBytes(path));
        Assert.Equal(2, Directory.GetFiles(dir).Length);
    }

    [Fact]
    public void Jpeg_still_changes_only_the_tag()
    {
        var path = Path.Combine(dir, "photo.jpg");
        File.WriteAllBytes(path, Encode(new JpegBitmapEncoder(), Pattern(alpha: false)));
        Assert.Equal(RotationSave.Tag, PhotoRotation.Plan(path).Kind);
        var length = new FileInfo(path).Length;

        PhotoRotation.Save(path, PhotoOrientation.Rotate90, copy: false);

        using var photo = PhotoSource.Open(path);
        Assert.Equal(PhotoOrientation.Rotate90, photo.Orientation);
        Assert.Equal((W, H), (photo.Width, photo.Height));
        Assert.Equal(length + 36, new FileInfo(path).Length);
    }

    [Fact]
    public void Animated_gif_is_left_alone()
    {
        var path = Path.Combine(dir, "moving.gif");
        var encoder = new GifBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Pattern(alpha: false)));
        encoder.Frames.Add(BitmapFrame.Create(Pattern(alpha: false)));
        using (var file = File.Create(path)) encoder.Save(file);

        Assert.Equal(RotationSave.Animated, PhotoRotation.Plan(path).Kind);
        Assert.Throws<NotSupportedException>(() => PhotoRotation.Save(path, PhotoOrientation.Rotate90, copy: true));
        Assert.Single(Directory.GetFiles(dir));
    }

    // the photo as the view shows it: mirrored first, then turned clockwise
    private static byte[] Expected(byte[] pixels, int width, int height, PhotoOrientation orientation)
    {
        var (flip, angle) = orientation.Transform();
        var current = pixels;
        int w = width, h = height;
        if (flip) current = Map(current, w, h, w, h, (x, y) => (w - 1 - x, y));
        for (var turns = angle / 90; turns > 0; turns--)
        {
            int ow = w, oh = h;
            current = Map(current, ow, oh, oh, ow, (x, y) => (y, oh - 1 - x));
            (w, h) = (oh, ow);
        }
        return current;
    }

    // out(x, y) = in(from(x, y))
    private static byte[] Map(byte[] pixels, int inWidth, int inHeight, int outWidth, int outHeight, Func<int, int, (int X, int Y)> from)
    {
        var result = new byte[outWidth * outHeight * 4];
        for (var y = 0; y < outHeight; y++)
        for (var x = 0; x < outWidth; x++)
        {
            var (sx, sy) = from(x, y);
            Array.Copy(pixels, (sy * inWidth + sx) * 4, result, (y * outWidth + x) * 4, 4);
        }
        return result;
    }

    private static BitmapSource Pattern(bool alpha, int width = W, int height = H)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            pixels[i] = (byte)(x * 5);
            pixels[i + 1] = (byte)(y * 9);
            pixels[i + 2] = (byte)(x * y);
            pixels[i + 3] = alpha ? (byte)(255 - x) : (byte)255;
        }
        return BitmapSource.Create(width, height, 96, 96, alpha ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, pixels, width * 4);
    }

    private static byte[] Encode(BitmapEncoder encoder, BitmapSource source, BitmapMetadata? meta = null)
    {
        encoder.Frames.Add(BitmapFrame.Create(source, null, meta, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapFrame Frame(byte[] file) =>
        BitmapDecoder.Create(new MemoryStream(file), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];

    private static BitmapSource Decode(byte[] file) => Frame(file);

    private static byte[] Pixels(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);
        return pixels;
    }
}
