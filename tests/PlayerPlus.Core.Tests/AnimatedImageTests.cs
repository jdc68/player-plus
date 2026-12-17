using System.Buffers.Binary;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPlus.Imaging;

namespace PlayerPlus.Core.Tests;

public sealed class AnimatedImageTests
{
    [Fact]
    public void Gif_with_two_frames_is_animated()
    {
        Assert.True(AnimatedImage.Check(Gif(frames: 2)));
    }

    [Fact]
    public void Gif_with_one_frame_is_still()
    {
        Assert.False(AnimatedImage.Check(Gif(frames: 1)));
    }

    [Fact]
    public void Png_is_still_and_apng_is_animated()
    {
        var png = Png();
        Assert.False(AnimatedImage.Check(png));
        Assert.True(AnimatedImage.Check(WithActl(png, frames: 3)));
        Assert.False(AnimatedImage.Check(WithActl(png, frames: 1)));
    }

    [Fact]
    public void Webp_goes_by_the_animation_flag()
    {
        Assert.True(AnimatedImage.Check(WebpVp8x(flags: 0x12)));
        Assert.False(AnimatedImage.Check(WebpVp8x(flags: 0x10)));
        Assert.False(AnimatedImage.Check("RIFF\0\0\0\0WEBPVP8 \0\0\0\0"u8));
    }

    [Fact]
    public void Other_or_cut_files_are_still()
    {
        Assert.False(AnimatedImage.Check([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.False(AnimatedImage.Check("GIF89a"u8));
        Assert.False(AnimatedImage.Check(Gif(frames: 2).AsSpan(0, 40)));
        Assert.False(AnimatedImage.Check([]));
    }

    [Fact]
    public void Photo_source_reports_animation()
    {
        using var moving = PhotoSource.Open(Gif(frames: 2));
        using var still = PhotoSource.Open(Png());
        Assert.True(moving.IsAnimated);
        Assert.False(still.IsAnimated);
    }

    private static BitmapSource Picture(Color color)
    {
        var palette = new BitmapPalette([Colors.Black, color]);
        var pixels = new byte[16 * 16];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i % 3 == 0 ? 1 : 0);
        return BitmapSource.Create(16, 16, 96, 96, PixelFormats.Indexed8, palette, pixels, 16);
    }

    private static byte[] Gif(int frames)
    {
        var encoder = new GifBitmapEncoder();
        for (var i = 0; i < frames; i++) encoder.Frames.Add(BitmapFrame.Create(Picture(i % 2 == 0 ? Colors.Red : Colors.Blue)));
        using var s = new MemoryStream();
        encoder.Save(s);
        return s.ToArray();
    }

    private static byte[] Png()
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(Picture(Colors.Red)));
        using var s = new MemoryStream();
        encoder.Save(s);
        return s.ToArray();
    }

    // acTL right after IHDR, as APNG writers put it; the CRC is not checked
    private static byte[] WithActl(byte[] png, uint frames)
    {
        var ihdrEnd = 8 + 12 + 13;
        var chunk = new byte[20];
        BinaryPrimitives.WriteUInt32BigEndian(chunk, 8);
        "acTL"u8.CopyTo(chunk.AsSpan(4));
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8), frames);
        return [.. png.AsSpan(0, ihdrEnd), .. chunk, .. png.AsSpan(ihdrEnd)];
    }

    private static byte[] WebpVp8x(byte flags)
    {
        var file = new byte[30];
        "RIFF"u8.CopyTo(file);
        "WEBP"u8.CopyTo(file.AsSpan(8));
        "VP8X"u8.CopyTo(file.AsSpan(12));
        file[16] = 10;
        file[20] = flags;
        return file;
    }
}
