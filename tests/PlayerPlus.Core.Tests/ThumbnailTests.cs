using System.Buffers.Binary;
using System.Text;
using ImageMagick;
using Microsoft.Win32;
using PlayerPlus.Core.Playback;
using PlayerPlus.Core.Setup;
using PlayerPlus.Thumbnails;

namespace PlayerPlus.Core.Tests;

public sealed class ThumbnailTests : IDisposable
{
    private readonly string dir = Directory.CreateTempSubdirectory("pp-thumb-").FullName;
    private readonly string name = @"Software\PlayerPlusThumbTests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey user, machine;

    public ThumbnailTests()
    {
        user = Registry.CurrentUser.CreateSubKey(name + @"\user");
        machine = Registry.CurrentUser.CreateSubKey(name + @"\machine");
    }

    public void Dispose()
    {
        user.Dispose();
        machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
        Directory.Delete(dir, recursive: true);
    }

    [Theory]
    [InlineData("ape"), InlineData("wv"), InlineData("dsf"), InlineData("dff"), InlineData("id3v22"), InlineData("id3v24")]
    public void Music_shows_its_cover(string kind)
    {
        var red = Cover(MagickColors.Red);
        var file = kind switch
        {
            "ape" => [.. "MAC "u8, .. new byte[60], .. Ape(red)],
            // an ID3v1 tag after the APE one
            "wv" => [.. "wvpk"u8, .. new byte[60], .. Ape(red), .. "TAG"u8, .. new byte[125]],
            "dsf" => Dsf(Id3(3, red)),
            "dff" => Dff(Id3(3, red)),
            "id3v22" => Dsf(Id3(2, red)),
            _ => Dsf(Id3(4, red)),
        };
        var thumb = ThumbnailMaker.Make(new MemoryStream(file), 32);
        Assert.NotNull(thumb);
        Assert.Equal((32, 32), (thumb.Width, thumb.Height));
        Assert.True(thumb.Bgr32 is [< 40, < 40, > 200, 255, ..]);
    }

    [Fact]
    public void Broken_tags_give_nothing()
    {
        var whole = Dsf(Id3(3, Cover(MagickColors.Red)));
        for (var cut = 0; cut < whole.Length; cut += 7) Assert.Null(CoverArt.Read(new MemoryStream(whole[..cut])));
        Assert.Null(CoverArt.Read(new MemoryStream([.. "MAC "u8, .. new byte[200]])));
    }

    [Fact]
    public void Svg_is_told_by_content()
    {
        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 2 1\"><rect width=\"2\" height=\"1\" fill=\"red\"/></svg>"u8.ToArray();
        var thumb = ThumbnailMaker.Make(new MemoryStream(svg), 64);
        Assert.Equal((64, 32), (thumb!.Width, thumb.Height));
    }

    [Fact]
    public void Only_formats_without_a_handler_are_taken()
    {
        File.WriteAllText(Path.Combine(dir, ThumbnailHandlers.FileName), "");
        machine.CreateSubKey(@"Software\Classes\.flv\" + Handler).SetValue("", "{other}");
        user.CreateSubKey(@"Software\Classes\.svg\" + Handler).SetValue("", "{mine}");

        ThumbnailHandlers.Register(user, machine, dir, ext => ext != ".jxl");

        Assert.Null(Of(".flv"));
        Assert.Equal("{mine}", Of(".svg"));
        Assert.Null(Of(".heic"));
        Assert.Equal(ThumbnailHandlers.ClassId, Of(".jxl"));
        Assert.Equal(ThumbnailHandlers.ClassId, Of(".ape"));
        Assert.Equal("{" + ThumbnailProvider.ClassId + "}", ThumbnailHandlers.ClassId);

        // the extension came from the Store meanwhile
        ThumbnailHandlers.Register(user, machine, dir, _ => true);
        Assert.Null(Of(".jxl"));

        ThumbnailHandlers.Unregister(user);
        Assert.Null(Of(".ape"));
        Assert.Equal("{mine}", Of(".svg"));
        Assert.Null(user.OpenSubKey(@"Software\Classes\CLSID\" + ThumbnailHandlers.ClassId));
    }

    private const string Handler = @"ShellEx\{e357fccd-a995-4576-b01f-234630154e96}";

    private string? Of(string ext) => user.OpenSubKey($@"Software\Classes\{ext}\{Handler}")?.GetValue("") as string;

    private static byte[] Cover(MagickColor color)
    {
        using var image = new MagickImage(color, 48, 48);
        return image.ToByteArray(MagickFormat.Jpeg);
    }

    private static byte[] Ape(byte[] cover)
    {
        byte[] value = [.. "cover.jpg\0"u8, .. cover];
        byte[] item = [.. Little(value.Length), 2, 0, 0, 0, .. "Cover Art (Front)\0"u8, .. value];
        return [.. item, .. "APETAGEX"u8, .. Little(2000), .. Little(item.Length + 32), .. Little(1), .. new byte[12]];
    }

    private static byte[] Id3(int version, byte[] cover)
    {
        byte[] body = version == 2 ? [0, .. "JPG"u8, 3, 0, .. cover] : [1, .. "image/jpeg\0"u8, 3, 0xFF, 0xFE, (byte)'a', 0, 0, 0, .. cover];
        byte[] frame = version switch
        {
            2 => [.. "PIC"u8, (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body],
            3 => [.. "APIC"u8, .. Big(body.Length), 0, 0, .. body],
            _ => [.. "APIC"u8, .. Syncsafe(body.Length), 0, 0, .. body],
        };
        return [.. "ID3"u8, (byte)version, 0, 0, .. Syncsafe(frame.Length), .. frame];
    }

    private static byte[] Dsf(byte[] tag)
    {
        var head = new byte[92];
        "DSD "u8.CopyTo(head);
        BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(20), head.Length);
        return [.. head, .. tag];
    }

    private static byte[] Dff(byte[] tag) =>
        [.. "FRM8"u8, .. new byte[8], .. "DSD "u8, .. "PROP"u8, .. Big(0), .. Big(3), 1, 2, 3, 0, .. "ID3 "u8, .. Big(0), .. Big(tag.Length), .. tag];

    private static byte[] Little(int n) => BitConverter.GetBytes(n);

    private static byte[] Big(int n) => [(byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n];

    private static byte[] Syncsafe(int n) => [(byte)(n >> 21 & 0x7F), (byte)(n >> 14 & 0x7F), (byte)(n >> 7 & 0x7F), (byte)(n & 0x7F)];
}
