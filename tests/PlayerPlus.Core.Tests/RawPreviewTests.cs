using System.Buffers.Binary;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPlus.Imaging;

namespace PlayerPlus.Core.Tests;

public sealed class RawPreviewTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("pp-raw-").FullName;

    public void Dispose() => Directory.Delete(dir, recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tiff_raw_gives_its_largest_jpeg_and_orientation(bool little)
    {
        var small = Jpeg(16, 12);
        var big = Jpeg(64, 48);
        // IFD0: small preview through 0x201, a SubIFD with the big one, then a lossless strip larger than both
        var lossless = Lossless(big.Length * 3);
        var file = new TiffBuilder(little);
        var subIfd = file.Ifd((0x201, 4, (uint)file.Blob(big)), (0x202, 4, (uint)big.Length));
        var strip = file.Blob(lossless);
        file.Root((0x112, 3, 6), (0x103, 3, 6), (0x111, 4, (uint)strip), (0x117, 4, (uint)lossless.Length),
            (0x14A, 4, (uint)subIfd), (0x201, 4, (uint)file.Blob(small)), (0x202, 4, (uint)small.Length));
        var path = Save("a.arw", file.Bytes());

        var found = RawPreview.Read(path);

        Assert.NotNull(found);
        Assert.Equal(big, found.Bytes);
        Assert.Equal(PhotoOrientation.Rotate90, found.Orientation);
        using var photo = PhotoSource.Open(found.Bytes);
        Assert.Equal((64, 48), (photo.Width, photo.Height));
    }

    [Fact]
    public void Cr2_strip_jpeg_is_found()
    {
        var big = Jpeg(48, 32);
        var file = new TiffBuilder(little: true);
        var strip = file.Blob(big);
        file.Root((0x103, 3, 6), (0x111, 4, (uint)strip), (0x117, 4, (uint)big.Length));

        Assert.Equal(big, RawPreview.Read(Save("b.cr2", file.Bytes()))?.Bytes);
    }

    [Fact]
    public void Raf_header_points_at_the_jpeg()
    {
        var jpeg = Jpeg(40, 30);
        var head = new byte[100];
        Encoding.ASCII.GetBytes("FUJIFILMCCD-RAW 0201FF383501").CopyTo(head, 0);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(84), 100);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(88), (uint)jpeg.Length);

        var found = RawPreview.Read(Save("c.raf", [.. head, .. jpeg]));

        Assert.Equal(jpeg, found?.Bytes);
        Assert.Null(found?.Orientation);
    }

    [Fact]
    public void Cr3_preview_box_is_found()
    {
        var jpeg = Jpeg(40, 30);
        byte[] uuid = [0xEA, 0xF4, 0x2B, 0x5E, 0x1C, 0x98, 0x4B, 0x88, 0xB9, 0xFB, 0xB7, 0xDC, 0x40, 0x6E, 0x4D, 0x16];
        byte[] prvw = [.. Box("PRVW", [.. new byte[16], .. jpeg])];
        byte[] file = [.. Box("ftyp", [.. "crx "u8, 0, 0, 0, 1, .. "crx isom"u8]), .. Box("moov", new byte[40]), .. Box("uuid", [.. uuid, .. new byte[8], .. prvw])];

        Assert.Equal(jpeg, RawPreview.Read(Save("d.cr3", file))?.Bytes);
    }

    [Fact]
    public void File_without_preview_gives_null()
    {
        var file = new TiffBuilder(little: true);
        file.Root((0x100, 3, 10));
        Assert.Null(RawPreview.Read(Save("e.nef", file.Bytes())));
        Assert.Null(RawPreview.Read(Save("f.arw", Encoding.ASCII.GetBytes("not a raw file at all"))));
    }

    [Fact]
    public void Formats_are_known_by_content()
    {
        Assert.Equal("HEIC", Codecs.FormatOf(Box("ftyp", [.. "heic"u8, 0, 0, 0, 0, .. "mif1heic"u8]), "x.jpg"));
        Assert.Equal("AVIF", Codecs.FormatOf(Box("ftyp", [.. "mif1"u8, 0, 0, 0, 0, .. "avifmif1"u8]), "x.heic"));
        Assert.Equal("RAW", Codecs.FormatOf(Box("ftyp", [.. "crx "u8, 0, 0, 0, 1, .. "crx "u8]), "x.cr3"));
        Assert.Equal("JPEG XL", Codecs.FormatOf([0xFF, 0x0A, 1, 2], "x.jxl"));
        Assert.Equal("JPEG XL", Codecs.FormatOf([0, 0, 0, 0x0C, .. "JXL \r\n"u8, 0x87, 0x0A], "x.jxl"));
        Assert.Equal("WebP", Codecs.FormatOf([.. "RIFF"u8, 0, 0, 0, 0, .. "WEBPVP8 "u8], "x.webp"));
        Assert.Equal("RAW", Codecs.FormatOf([.. "II*\0"u8, 8, 0, 0, 0], "x.ARW"));
        // a plain TIFF needs nothing extra
        Assert.Null(Codecs.FormatOf([.. "II*\0"u8, 8, 0, 0, 0], "x.tif"));
        Assert.Null(Codecs.FormatOf(Jpeg(8, 8), "x.heic"));
    }

    [Fact]
    public void Missing_names_only_what_is_absent()
    {
        const int noDecoder = unchecked((int)0x88982F50), notInstalled = unchecked((int)0x88982F8B), broken = unchecked((int)0x88982F61);
        var heic = Box("ftyp", [.. "heic"u8, 0, 0, 0, 0, .. "mif1heic"u8]);

        // the HEIF decoder is there, the frame fails without HEVC
        var missing = Codecs.Missing(heic, "x.heic", broken, c => c != Codec.Hevc);
        Assert.NotNull(missing);
        Assert.Equal("HEIC", missing.Format);
        var extension = Assert.Single(missing.Extensions);
        Assert.Equal("HEVC Video Extensions", extension.Name);
        Assert.Equal("ms-windows-store://pdp/?ProductId=9NMZLZ57R3T7", extension.Link);

        Assert.Equal(["HEIF Image Extension", "HEVC Video Extensions"], Codecs.Missing(heic, "x.heic", noDecoder, _ => false)!.Extensions.Select(e => e.Name));
        Assert.Equal(["HEIF Image Extension"], Codecs.Missing(heic, "x.heic", noDecoder, _ => true)!.Extensions.Select(e => e.Name));
        Assert.Equal(["JPEG XL Image Extension"], Codecs.Missing([0xFF, 0x0A, 1, 2], "x.jxl", notInstalled, _ => true)!.Extensions.Select(e => e.Name));
        // a broken file with every codec in place
        Assert.Null(Codecs.Missing(heic, "x.heic", broken, _ => true));
        Assert.Null(Codecs.Missing([0xFF, 0x0A, 1, 2], "x.jxl", broken, _ => true));
        Assert.Null(Codecs.Missing(Jpeg(8, 8), "x.jpg", noDecoder, _ => false));
    }

    private string Save(string name, byte[] bytes)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static byte[] Box(string type, byte[] body)
    {
        var box = new byte[8 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        body.CopyTo(box, 8);
        return box;
    }

    private static byte[] Jpeg(int w, int h)
    {
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, new byte[w * 4 * h], w * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    // SOI, then a lossless frame header the viewer can't show
    private static byte[] Lossless(int length)
    {
        var bytes = new byte[length];
        bytes[0] = 0xFF;
        bytes[1] = 0xD8;
        bytes[2] = 0xFF;
        bytes[3] = 0xC3;
        bytes[5] = 8;
        return bytes;
    }

    private sealed class TiffBuilder(bool little)
    {
        private readonly List<byte> bytes = [.. little ? "II*\0"u8.ToArray() : "MM\0*"u8.ToArray(), 0, 0, 0, 0];

        public int Blob(byte[] data)
        {
            var at = bytes.Count;
            bytes.AddRange(data);
            if (bytes.Count % 2 == 1) bytes.Add(0);
            return at;
        }

        public int Ifd(params (ushort Tag, ushort Type, uint Value)[] entries)
        {
            var ifd = new byte[2 + entries.Length * 12 + 4];
            U16(ifd, 0, (ushort)entries.Length);
            for (var i = 0; i < entries.Length; i++)
            {
                var (tag, type, value) = entries[i];
                var e = 2 + i * 12;
                U16(ifd, e, tag);
                U16(ifd, e + 2, type);
                U32(ifd, e + 4, 1);
                if (type == 3) U16(ifd, e + 8, (ushort)value);
                else U32(ifd, e + 8, value);
            }
            return Blob(ifd);
        }

        public void Root(params (ushort Tag, ushort Type, uint Value)[] entries)
        {
            var at = Ifd(entries);
            var head = new byte[4];
            U32(head, 0, (uint)at);
            for (var i = 0; i < 4; i++) bytes[4 + i] = head[i];
        }

        public byte[] Bytes() => [.. bytes];

        private void U16(byte[] b, int i, ushort v)
        {
            if (little) BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(i), v);
            else BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(i), v);
        }

        private void U32(byte[] b, int i, uint v)
        {
            if (little) BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i), v);
            else BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(i), v);
        }
    }
}
