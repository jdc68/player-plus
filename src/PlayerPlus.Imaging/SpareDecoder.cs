using System.Text;
using ImageMagick;

namespace PlayerPlus.Imaging;

// pictures Windows can't open by itself: HEIC, AVIF and JPEG XL without their extensions, and SVG
internal static class SpareDecoder
{
    // a drawing has no size of its own worth keeping; this leaves room to zoom in
    private const int VectorSide = 4096;
    private const int DarkBelow = 70;
    private const string Light = "#F2F2F2";

    // not a static constructor: that would load ImageMagick for every photo
    private static readonly Lazy<bool> Limits = new(() =>
    {
        // a small file can claim a picture of gigabytes
        ResourceLimits.Width = ResourceLimits.Height = 32768;
        ResourceLimits.Memory = 2UL << 30;
        ResourceLimits.Disk = 0;
        return true;
    });

    public static bool Reads(string? format) => format is "HEIC" or "AVIF" or "JPEG XL";

    public static bool IsSvg(ReadOnlySpan<byte> head, string path)
    {
        if (!path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return false;
        var text = Encoding.UTF8.GetString(head[..Math.Min(head.Length, 4096)]).TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        return text.StartsWith('<');
    }

    public static MagickImage Picture(ReadOnlySpan<byte> file, string format)
    {
        var settings = new MagickReadSettings { Format = format switch { "HEIC" => MagickFormat.Heic, "AVIF" => MagickFormat.Avif, _ => MagickFormat.Jxl }, FrameIndex = 0, FrameCount = 1 };
        return Guard(file, settings, Read);
    }

    public static (int Width, int Height) VectorSize(ReadOnlySpan<byte> file) =>
        Guard(file, Vector(VectorSide, VectorSide), static (f, s) =>
        {
            var info = new MagickImageInfo(f.ToArray(), s);
            var scale = (double)VectorSide / Math.Max(info.Width, info.Height);
            return (Math.Max(1, (int)Math.Round(info.Width * scale)), Math.Max(1, (int)Math.Round(info.Height * scale)));
        });

    public static MagickImage Draw(ReadOnlySpan<byte> file, int width, int height)
    {
        var image = Guard(file, Vector(width, height), Read);
        if (image.Width != width || image.Height != height)
            image.Resize(new MagickGeometry((uint)width, (uint)height) { IgnoreAspectRatio = true });
        // black icons vanish on the dark tiles
        if (image.HasAlpha && IsDark(image))
        {
            image.BackgroundColor = new MagickColor(Light);
            image.Alpha(AlphaAction.Remove);
        }
        return image;
    }

    public static byte[] Bgra(MagickImage image)
    {
        using var pixels = image.GetPixels();
        return pixels.ToByteArray(PixelMapping.BGRA) ?? throw new InvalidDataException("No pixels.");
    }

    private static MagickReadSettings Vector(int width, int height) =>
        new() { Format = MagickFormat.Svg, Width = (uint)width, Height = (uint)height, BackgroundColor = MagickColors.Transparent };

    private static MagickImage Read(ReadOnlySpan<byte> file, MagickReadSettings settings) => new(file, settings);

    private delegate T Reader<out T>(ReadOnlySpan<byte> file, MagickReadSettings settings);

    // callers know a broken file by InvalidDataException
    private static T Guard<T>(ReadOnlySpan<byte> file, MagickReadSettings settings, Reader<T> read)
    {
        try
        {
            _ = Limits.Value;
            return read(file, settings);
        }
        catch (Exception e) when (e is MagickException or DllNotFoundException)
        {
            throw new InvalidDataException(e.Message, e);
        }
    }

    private static bool IsDark(MagickImage image)
    {
        using var small = image.Clone();
        small.Resize(64, 64);
        using var pixels = small.GetPixels();
        var bgra = pixels.ToByteArray(PixelMapping.BGRA)!;
        long light = 0, seen = 0;
        for (var i = 0; i < bgra.Length; i += 4)
        {
            light += (bgra[i] * 11 + bgra[i + 1] * 59 + bgra[i + 2] * 30) / 100 * bgra[i + 3];
            seen += bgra[i + 3];
        }
        return seen > 0 && light / seen < DarkBelow;
    }
}
