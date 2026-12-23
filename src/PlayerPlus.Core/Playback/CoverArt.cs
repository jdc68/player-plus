using System.Buffers.Binary;
using System.Text;

namespace PlayerPlus.Core.Playback;

// the cover inside APE, WavPack and DSD files, which Windows doesn't read
public static class CoverArt
{
    private const int MaxTag = 64 << 20;

    public static byte[]? Read(Stream file)
    {
        try
        {
            return Find(file);
        }
        catch (Exception e) when (e is EndOfStreamException or ArgumentException or OverflowException)
        {
            // a cut or broken tag
            return null;
        }
    }

    private static byte[]? Find(Stream file)
    {
        var head = Bytes(file, 0, (int)Math.Min(28, file.Length));
        if (head.Length < 28) return null;
        if (head.AsSpan().StartsWith("DSD "u8))
        {
            var at = BinaryPrimitives.ReadInt64LittleEndian(head.AsSpan(20));
            return at > 0 ? Id3(file, at) : null;
        }
        if (head.AsSpan().StartsWith("FRM8"u8)) return Dsdiff(file);
        return ApeTag(file) ?? (head.AsSpan().StartsWith("ID3"u8) ? Id3(file, 0) : null);
    }

    private static byte[]? Dsdiff(Stream file)
    {
        long at = 16;
        while (at + 12 <= file.Length)
        {
            var chunk = Bytes(file, at, 12);
            var size = BinaryPrimitives.ReadInt64BigEndian(chunk.AsSpan(4));
            if (size < 0) return null;
            if (chunk.AsSpan().StartsWith("ID3 "u8)) return Id3(file, at + 12);
            at = checked(at + 12 + size + (size & 1));
        }
        return null;
    }

    private static byte[]? ApeTag(Stream file)
    {
        // an old ID3v1 tag may sit after it
        foreach (var end in new[] { file.Length, file.Length - 128 })
        {
            if (end < 32) continue;
            var footer = Bytes(file, end - 32, 32);
            if (!footer.AsSpan().StartsWith("APETAGEX"u8)) continue;
            var size = BinaryPrimitives.ReadInt32LittleEndian(footer.AsSpan(12));
            if (size is < 32 or > MaxTag || size > end) return null;
            var tag = Bytes(file, end - size, size - 32);
            byte[]? any = null;
            var at = 0;
            while (at + 8 < tag.Length)
            {
                var length = BinaryPrimitives.ReadInt32LittleEndian(tag.AsSpan(at));
                var name = tag.AsSpan(at + 8);
                var nameEnd = name.IndexOf((byte)0);
                if (nameEnd < 0 || length < 0) break;
                var key = Encoding.ASCII.GetString(name[..nameEnd]);
                var value = tag.AsSpan(at + 8 + nameEnd + 1, length);
                if (key.StartsWith("Cover Art", StringComparison.OrdinalIgnoreCase) && value.IndexOf((byte)0) is >= 0 and var text)
                {
                    // the picture's file name comes first
                    var picture = value[(text + 1)..].ToArray();
                    if (key.Contains("Front", StringComparison.OrdinalIgnoreCase)) return picture;
                    any ??= picture;
                }
                at += 8 + nameEnd + 1 + length;
            }
            return any;
        }
        return null;
    }

    private static byte[]? Id3(Stream file, long start)
    {
        var header = Bytes(file, start, 10);
        if (!header.AsSpan().StartsWith("ID3"u8)) return null;
        var version = header[3];
        var size = Syncsafe(header.AsSpan(6));
        if (version is < 2 or > 4 || size > MaxTag) return null;
        var tag = Bytes(file, start + 10, size);
        if (version < 4 && (header[5] & 0x80) != 0) tag = Resync(tag);
        var at = 0;
        if (version > 2 && (header[5] & 0x40) != 0)
            at = version == 4 ? Syncsafe(tag) : BinaryPrimitives.ReadInt32BigEndian(tag) + 4;
        var headerSize = version == 2 ? 6 : 10;
        byte[]? any = null;
        while (at + headerSize < tag.Length && tag[at] != 0)
        {
            var frame = tag.AsSpan(at);
            var length = version switch
            {
                2 => frame[3] << 16 | frame[4] << 8 | frame[5],
                3 => BinaryPrimitives.ReadInt32BigEndian(frame[4..]),
                _ => Syncsafe(frame[4..]),
            };
            var body = frame.Slice(headerSize, length);
            if (frame.StartsWith(version == 2 ? "PIC"u8 : "APIC"u8))
            {
                var resync = version == 4 && (frame[9] & 0x02) != 0;
                if (version == 4 && (frame[9] & 0x01) != 0) body = body[4..];
                var (type, picture) = Picture(resync ? Resync(body) : body, version);
                if (type == 3) return picture;
                any ??= picture;
            }
            at += headerSize + length;
        }
        return any;
    }

    // encoding, MIME type, picture type, description, data
    private static (int Type, byte[] Data) Picture(ReadOnlySpan<byte> body, int version)
    {
        var at = version == 2 ? 4 : 1 + body[1..].IndexOf((byte)0) + 1;
        var type = body[at++];
        var wide = body[0] is 1 or 2;
        if (!wide) return (type, body[(at + body[at..].IndexOf((byte)0) + 1)..].ToArray());
        while (body[at] != 0 || body[at + 1] != 0) at += 2;
        return (type, body[(at + 2)..].ToArray());
    }

    private static byte[] Resync(ReadOnlySpan<byte> data)
    {
        var plain = new List<byte>(data.Length);
        for (var i = 0; i < data.Length; i++)
        {
            plain.Add(data[i]);
            if (data[i] == 0xFF && i + 1 < data.Length && data[i + 1] == 0) i++;
        }
        return [.. plain];
    }

    private static int Syncsafe(ReadOnlySpan<byte> b) => (b[0] & 0x7F) << 21 | (b[1] & 0x7F) << 14 | (b[2] & 0x7F) << 7 | b[3] & 0x7F;

    private static byte[] Bytes(Stream file, long at, int count)
    {
        if (at < 0 || at + count > file.Length) throw new EndOfStreamException();
        file.Position = at;
        var bytes = new byte[count];
        file.ReadExactly(bytes);
        return bytes;
    }
}
