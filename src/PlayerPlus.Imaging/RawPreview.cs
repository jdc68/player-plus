using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;

namespace PlayerPlus.Imaging;

public sealed record EmbeddedJpeg(byte[] Bytes, PhotoOrientation? Orientation);

public static class RawPreview
{
    private static readonly string[] Extensions = [".dng", ".cr2", ".cr3", ".nef", ".arw", ".raf", ".orf"];
    private static readonly byte[] Cr3PreviewUuid = [0xEA, 0xF4, 0x2B, 0x5E, 0x1C, 0x98, 0x4B, 0x88, 0xB9, 0xFB, 0xB7, 0xDC, 0x40, 0x6E, 0x4D, 0x16];
    private const int MaxIfds = 64;
    private const int MaxJpeg = 64 << 20;
    // markers before the frame header: EXIF, MPF and maker blocks
    private const int HeaderBytes = 256 << 10;

    public static bool IsRaw(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // the largest JPEG the camera put inside, null when there is none
    public static EmbeddedJpeg? Read(string path)
    {
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var reader = new Reader(file);
        var head = reader.Bytes(0, 96);
        if (head.Length < 16) return null;
        var found = new List<(long Offset, long Length)>();
        PhotoOrientation? orientation = null;
        if (head.AsSpan().StartsWith("FUJIFILMCCD-RAW"u8))
        {
            // the header keeps the JPEG's place, big-endian
            if (head.Length >= 92) found.Add((BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(84)), BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(88))));
        }
        else if (head.AsSpan(4, 4).SequenceEqual("ftyp"u8)) Cr3(reader, found);
        else orientation = Tiff(reader, head, found);

        foreach (var (offset, length) in found.OrderByDescending(f => f.Length))
        {
            if (length < 4 || length > MaxJpeg || offset <= 0 || offset + length > reader.Length) continue;
            if (!IsPlainJpeg(reader.Bytes(offset, (int)Math.Min(length, HeaderBytes)))) continue;
            var bytes = reader.Bytes(offset, (int)length);
            if (bytes.Length == length) return new EmbeddedJpeg(bytes, orientation);
        }
        return null;
    }

    // baseline or progressive; the lossless JPEG some cameras keep the sensor data in can't be shown
    private static bool IsPlainJpeg(ReadOnlySpan<byte> b)
    {
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return false;
        var i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF) return false;
            var marker = b[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }
            if (marker is 0xC0 or 0xC1 or 0xC2) return true;
            if (marker is >= 0xC3 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC || marker is 0xD9 or 0xDA) return false;
            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(b[(i + 2)..]);
        }
        return false;
    }

    // TIFF-based RAW (ARW, NEF, CR2, DNG, ORF): previews hang off IFD0, its chain and the SubIFDs
    private static PhotoOrientation? Tiff(Reader r, byte[] head, List<(long, long)> found)
    {
        if (head[0] == 'I' && head[1] == 'I') r.Little = true;
        else if (head[0] == 'M' && head[1] == 'M') r.Little = false;
        else return null;
        // 42, then ORF's RO and RS and RW2's 0x55
        if (r.U16(head, 2) is not (42 or 0x4F52 or 0x5352 or 0x55)) return null;

        PhotoOrientation? orientation = null;
        var visited = new HashSet<long>();
        var queue = new Queue<long>();
        queue.Enqueue(r.U32(head, 4));
        var first = true;
        while (queue.Count > 0 && visited.Count < MaxIfds)
        {
            var at = queue.Dequeue();
            if (at < 8 || at >= r.Length || !visited.Add(at)) continue;
            var countBytes = r.Bytes(at, 2);
            if (countBytes.Length < 2) continue;
            int n = r.U16(countBytes, 0);
            if (n is 0 or > 1000) continue;
            var entries = r.Bytes(at + 2, n * 12 + 4);
            if (entries.Length < n * 12) continue;

            long jpeg = 0, jpegLength = 0, strip = 0, stripLength = 0;
            uint compression = 0;
            for (var i = 0; i < n; i++)
            {
                var e = i * 12;
                var tag = r.U16(entries, e);
                var type = r.U16(entries, e + 2);
                var count = r.U32(entries, e + 4);
                long value = type == 3 && count == 1 ? r.U16(entries, e + 8) : r.U32(entries, e + 8);
                switch (tag)
                {
                    case 0x103: compression = (uint)value; break;
                    case 0x111 when count == 1: strip = value; break;
                    case 0x117 when count == 1: stripLength = value; break;
                    case 0x201: jpeg = value; break;
                    case 0x202: jpegLength = value; break;
                    case 0x112 when first && value is >= 1 and <= 8: orientation = (PhotoOrientation)value; break;
                    case 0x14A when count == 1: queue.Enqueue(value); break;
                    case 0x14A:
                        var list = r.Bytes(value, (int)Math.Min(count, 16) * 4);
                        for (var j = 0; j + 4 <= list.Length; j += 4) queue.Enqueue(r.U32(list, j));
                        break;
                }
            }
            if (jpeg > 0 && jpegLength > 0) found.Add((jpeg, jpegLength));
            // CR2 keeps its full-size JPEG as a strip
            if (compression is 6 or 7 && strip > 0 && stripLength > 0) found.Add((strip, stripLength));
            if (entries.Length >= n * 12 + 4) queue.Enqueue(r.U32(entries, n * 12));
            first = false;
        }
        return orientation;
    }

    // CR3: a uuid box holds a PRVW box with a 1620 × 1080 JPEG
    private static void Cr3(Reader r, List<(long, long)> found)
    {
        long at = 0;
        for (var i = 0; i < 32 && at + 8 <= r.Length; i++)
        {
            var box = r.Bytes(at, 24);
            if (box.Length < 8) return;
            long size = BinaryPrimitives.ReadUInt32BigEndian(box);
            if (size == 1 && box.Length >= 16) size = (long)BinaryPrimitives.ReadUInt64BigEndian(box.AsSpan(8));
            else if (size == 0) size = r.Length - at;
            if (size < 8) return;
            if (box.Length == 24 && box.AsSpan(4, 4).SequenceEqual("uuid"u8) && box.AsSpan(8, 16).SequenceEqual(Cr3PreviewUuid))
            {
                var body = r.Bytes(at, (int)Math.Min(size, MaxJpeg));
                var prvw = body.AsSpan().IndexOf("PRVW"u8);
                if (prvw < 4) return;
                var end = Math.Min(body.Length, prvw - 4 + (long)BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(prvw - 4)));
                var start = body.AsSpan(prvw).IndexOf([(byte)0xFF, (byte)0xD8, (byte)0xFF]);
                if (start >= 0 && prvw + start < end) found.Add((at + prvw + start, end - prvw - start));
                return;
            }
            at += size;
        }
    }

    private sealed class Reader(SafeFileHandle file)
    {
        public long Length { get; } = RandomAccess.GetLength(file);

        public bool Little { get; set; } = true;

        public byte[] Bytes(long offset, int count)
        {
            if (offset < 0 || offset >= Length || count <= 0) return [];
            var bytes = new byte[(int)Math.Min(count, Length - offset)];
            var read = 0;
            while (read < bytes.Length)
            {
                var n = RandomAccess.Read(file, bytes.AsSpan(read), offset + read);
                if (n == 0) return bytes[..read];
                read += n;
            }
            return bytes;
        }

        public ushort U16(byte[] b, int i) =>
            Little ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(i)) : BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(i));

        public uint U32(byte[] b, int i) =>
            Little ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i)) : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(i));
    }
}
