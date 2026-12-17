using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace PlayerPlus.Imaging;

public static partial class JpegOrientation
{
    private const ushort OrientationTag = 0x0112;
    private const ushort TypeShort = 3;
    private const ushort TypeLong = 4;

    private static readonly string[] Extensions = [".jpg", ".jpeg", ".jpe", ".jfif"];

    public static bool CanWrite(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // a .jpg may hold a PNG or something else; an unreadable file is left to the write to report
    public static bool HoldsJpeg(string path)
    {
        Span<byte> head = stackalloc byte[3];
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return file.ReadAtLeast(head, 3, throwOnEndOfStream: false) == 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    // false when the file already says so
    public static bool Write(string path, PhotoOrientation orientation)
    {
        var before = File.ReadAllBytes(path);
        var after = With(before, orientation);
        if (after.AsSpan().SequenceEqual(before)) return false;
        Check(after, orientation);
        WriteChanges(path, before, after);
        return true;
    }

    // the original stays untouched
    public static string WriteCopy(string path, PhotoOrientation orientation)
    {
        var after = With(File.ReadAllBytes(path), orientation);
        Check(after, orientation);
        var modified = File.GetLastWriteTimeUtc(path);
        for (var n = 1; ; n++)
        {
            var copy = CopyPath(path, n);
            try
            {
                using (var file = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(after);
                }
                // like an Explorer copy, so it sorts next to the original
                File.SetLastWriteTimeUtc(copy, modified);
                return copy;
            }
            catch (IOException) when (File.Exists(copy) && n < 1000)
            {
            }
        }
    }

    public static string CopyPath(string path, int n = 1)
    {
        var name = Path.GetFileNameWithoutExtension(path) + (n == 1 ? " (rotated)" : $" (rotated {n})") + Path.GetExtension(path);
        return Path.Combine(Path.GetDirectoryName(path) ?? "", name);
    }

    // must read back right before it goes to disk
    private static void Check(byte[] jpeg, PhotoOrientation orientation)
    {
        using var check = PhotoSource.Open(jpeg);
        if (check.Orientation != orientation) throw new InvalidDataException("The orientation did not read back.");
    }

    public static byte[] With(byte[] jpeg, PhotoOrientation orientation)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8) throw new InvalidDataException("Not a JPEG file.");
        var data = (byte[])jpeg.Clone();
        int exif = -1, insertAt = 2, pos = 2;
        while (pos + 4 <= data.Length)
        {
            if (data[pos] != 0xFF) throw new InvalidDataException("Broken JPEG segment.");
            var marker = data[pos + 1];
            // fill bytes
            if (marker == 0xFF)
            {
                pos++;
                continue;
            }
            // the compressed image starts, no metadata after it
            if (marker is 0xDA or 0xD9) break;
            if (marker is >= 0xD0 and <= 0xD7 or 0x01)
            {
                pos += 2;
                continue;
            }
            var length = data[pos + 2] << 8 | data[pos + 3];
            if (length < 2 || pos + 2 + length > data.Length) throw new InvalidDataException("Broken JPEG segment.");
            var body = data.AsSpan(pos + 4, length - 2);
            if (marker == 0xE1 && exif < 0 && body.StartsWith("Exif\0\0"u8)) exif = pos;
            else if (marker == 0xE1 && body.StartsWith("http://ns.adobe.com/xap/1.0/\0"u8)) PatchXmp(body, orientation);
            // JFIF wants its APP0 first, a new EXIF block goes after it
            if (marker == 0xE0 && pos == insertAt) insertAt = pos + 2 + length;
            pos += 2 + length;
        }

        if (exif >= 0) return PatchExif(data, exif, orientation);
        return orientation == PhotoOrientation.Normal ? data : Insert(data, insertAt, NewExif(orientation));
    }

    private static byte[] PatchExif(byte[] data, int segment, PhotoOrientation orientation)
    {
        var length = data[segment + 2] << 8 | data[segment + 3];
        var tiffAt = segment + 10;
        var end = segment + 2 + length;
        var tiff = data.AsSpan(tiffAt, end - tiffAt);
        if (tiff.Length < 8) throw new InvalidDataException("Broken EXIF block.");
        var big = tiff[0] == 'M' && tiff[1] == 'M';
        if (!big && !(tiff[0] == 'I' && tiff[1] == 'I')) throw new InvalidDataException("Broken EXIF block.");

        var ifd = U32(tiff, 4, big);
        if (ifd < 8 || ifd + 2 > tiff.Length) throw new InvalidDataException("Broken EXIF block.");
        int count = U16(tiff, (int)ifd, big);
        var entries = (int)ifd + 2;
        if (entries + count * 12 + 4 > tiff.Length) throw new InvalidDataException("Broken EXIF block.");

        var value = (ushort)orientation;
        for (var i = 0; i < count; i++)
        {
            var e = entries + i * 12;
            if (U16(tiff, e, big) != OrientationTag) continue;
            switch (U16(tiff, e + 2, big))
            {
                case TypeShort: W16(tiff, e + 8, value, big); break;
                case TypeLong: W32(tiff, e + 8, value, big); break;
                default: throw new InvalidDataException("Odd EXIF orientation type.");
            }
            return data;
        }
        if (orientation == PhotoOrientation.Normal) return data;

        // no tag: a copy of IFD0 with it goes to the block end, so no offset moves
        var pad = tiff.Length % 2;
        var table = new byte[pad + 2 + (count + 1) * 12 + 4];
        var t = table.AsSpan(pad);
        W16(t, 0, (ushort)(count + 1), big);
        var o = 2;
        var added = false;
        for (var i = 0; i < count; i++)
        {
            var e = tiff.Slice(entries + i * 12, 12);
            // tags stay in ascending order, as TIFF asks
            if (!added && U16(e, 0, big) > OrientationTag)
            {
                Entry(t.Slice(o, 12), value, big);
                o += 12;
                added = true;
            }
            e.CopyTo(t.Slice(o));
            o += 12;
        }
        if (!added)
        {
            Entry(t.Slice(o, 12), value, big);
            o += 12;
        }
        // the next IFD (the thumbnail) stays linked
        tiff.Slice(entries + count * 12, 4).CopyTo(t.Slice(o));

        var grown = length + table.Length;
        if (grown > 0xFFFF) throw new InvalidDataException("The EXIF block is full.");
        W32(tiff, 4, (uint)(tiff.Length + pad), big);
        data[segment + 2] = (byte)(grown >> 8);
        data[segment + 3] = (byte)grown;
        return Insert(data, end, table);
    }

    private static void Entry(Span<byte> e, ushort value, bool big)
    {
        e.Clear();
        W16(e, 0, OrientationTag, big);
        W16(e, 2, TypeShort, big);
        W32(e, 4, 1, big);
        W16(e, 8, value, big);
    }

    // APP1 with a TIFF header and IFD0 holding only the orientation
    private static byte[] NewExif(PhotoOrientation orientation)
    {
        var block = new byte[2 + 2 + 6 + 8 + 2 + 12 + 4];
        var b = block.AsSpan();
        b[0] = 0xFF;
        b[1] = 0xE1;
        W16(b, 2, (ushort)(block.Length - 2), big: true);
        "Exif\0\0"u8.CopyTo(b[4..]);
        var tiff = b[10..];
        "MM"u8.CopyTo(tiff);
        W16(tiff, 2, 42, big: true);
        W32(tiff, 4, 8, big: true);
        W16(tiff, 8, 1, big: true);
        Entry(tiff.Slice(10, 12), (ushort)orientation, big: true);
        return block;
    }

    // one digit in place, the length stays
    private static void PatchXmp(Span<byte> body, PhotoOrientation orientation)
    {
        var text = Encoding.Latin1.GetString(body);
        foreach (Match m in XmpOrientation().Matches(text)) body[m.Groups[1].Index] = (byte)('0' + (int)orientation);
    }

    [GeneratedRegex("""tiff:Orientation\s*(?:=\s*["']|>)\s*([1-8])\s*["'<]""")]
    private static partial Regex XmpOrientation();

    private static byte[] Insert(byte[] data, int at, byte[] block)
    {
        var result = new byte[data.Length + block.Length];
        data.AsSpan(0, at).CopyTo(result);
        block.CopyTo(result.AsSpan(at));
        data.AsSpan(at).CopyTo(result.AsSpan(at + block.Length));
        return result;
    }

    // only the changed bytes go back
    private static void WriteChanges(string path, byte[] before, byte[] after)
    {
        var first = before.AsSpan().CommonPrefixLength(after);
        var end = after.Length;
        if (before.Length == after.Length)
        {
            while (end > first && before[end - 1] == after[end - 1]) end--;
        }
        using var file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
        file.Position = first;
        file.Write(after, first, end - first);
        if (before.Length != after.Length) file.SetLength(after.Length);
    }

    private static ushort U16(ReadOnlySpan<byte> s, int at, bool big) =>
        big ? BinaryPrimitives.ReadUInt16BigEndian(s[at..]) : BinaryPrimitives.ReadUInt16LittleEndian(s[at..]);

    private static uint U32(ReadOnlySpan<byte> s, int at, bool big) =>
        big ? BinaryPrimitives.ReadUInt32BigEndian(s[at..]) : BinaryPrimitives.ReadUInt32LittleEndian(s[at..]);

    private static void W16(Span<byte> s, int at, ushort v, bool big)
    {
        if (big) BinaryPrimitives.WriteUInt16BigEndian(s[at..], v);
        else BinaryPrimitives.WriteUInt16LittleEndian(s[at..], v);
    }

    private static void W32(Span<byte> s, int at, uint v, bool big)
    {
        if (big) BinaryPrimitives.WriteUInt32BigEndian(s[at..], v);
        else BinaryPrimitives.WriteUInt32LittleEndian(s[at..], v);
    }
}
