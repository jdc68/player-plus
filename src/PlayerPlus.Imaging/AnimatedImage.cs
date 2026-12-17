using System.Buffers.Binary;

namespace PlayerPlus.Imaging;

public static class AnimatedImage
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    // GIF with a second frame, APNG, animated WebP; reads only the headers
    public static bool Check(ReadOnlySpan<byte> file)
    {
        if (file.StartsWith("GIF87a"u8) || file.StartsWith("GIF89a"u8)) return GifHasTwoFrames(file);
        if (file.StartsWith(PngSignature)) return PngIsAnimated(file);
        if (file.Length >= 21 && file.StartsWith("RIFF"u8) && file[8..12].SequenceEqual("WEBP"u8) && file[12..16].SequenceEqual("VP8X"u8))
            return (file[20] & 0x02) != 0;
        return false;
    }

    private static bool GifHasTwoFrames(ReadOnlySpan<byte> file)
    {
        if (file.Length < 13) return false;
        var at = 13;
        if ((file[10] & 0x80) != 0) at += 3 << ((file[10] & 7) + 1);
        var frames = 0;
        while (at < file.Length)
        {
            switch (file[at])
            {
                case 0x21:
                    at = SkipSubBlocks(file, at + 2);
                    break;
                case 0x2C:
                    if (++frames > 1) return true;
                    if (at + 10 > file.Length) return false;
                    var packed = file[at + 9];
                    at += 10;
                    if ((packed & 0x80) != 0) at += 3 << ((packed & 7) + 1);
                    // LZW minimum code size, then the data
                    at = SkipSubBlocks(file, at + 1);
                    break;
                default:
                    return false;
            }
        }
        return false;
    }

    private static int SkipSubBlocks(ReadOnlySpan<byte> file, int at)
    {
        while (at < file.Length && file[at] != 0) at += file[at] + 1;
        return at + 1;
    }

    // acTL comes before the first IDAT; one frame is a still picture
    private static bool PngIsAnimated(ReadOnlySpan<byte> file)
    {
        var at = 8;
        while (at + 12 <= file.Length)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(file[at..]);
            var type = file.Slice(at + 4, 4);
            if (type.SequenceEqual("IDAT"u8)) return false;
            if (type.SequenceEqual("acTL"u8)) return at + 12 <= file.Length && BinaryPrimitives.ReadUInt32BigEndian(file[(at + 8)..]) > 1;
            if (length > int.MaxValue - at - 12) return false;
            at += 12 + (int)length;
        }
        return false;
    }
}
