using System.Runtime.InteropServices;

namespace PlayerPlus.Imaging;

public enum Codec
{
    Heif,
    Hevc,
    Av1,
    Jxl,
    Raw,
    Webp,
}

public sealed record StoreExtension(string Name, string ProductId)
{
    public string Link => $"ms-windows-store://pdp/?ProductId={ProductId}";
}

public sealed record MissingCodec(string Format, IReadOnlyList<StoreExtension> Extensions);

public static unsafe partial class Codecs
{
    // a comma list (heif, hevc, av1, jxl, raw, webp) the app treats as not installed, for testing the hints
    public const string HideVariable = "PLAYERPLUS_HIDE_CODECS";
    public const int ComponentNotFound = unchecked((int)0x88982F50);
    // a codec registered with Windows but not installed, as JPEG XL is without its extension
    private const int ComponentInitializeFailure = unchecked((int)0x88982F8B);
    private const int Fail = unchecked((int)0x80004005);

    private static readonly HashSet<Codec> Hidden = ParseHidden(Environment.GetEnvironmentVariable(HideVariable));

    private static readonly Guid VideoDecoder = new("d6c02d4b-6833-45b4-971a-05a4b04bab91");
    private static readonly Guid VideoMajor = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid HevcSubtype = new("43564548-0000-0010-8000-00aa00389b71");
    private static readonly Guid Av1Subtype = new("31305641-0000-0010-8000-00aa00389b71");

    // MFT_ENUM_FLAG_SYNCMFT | ASYNCMFT | HARDWARE | FIELDOFUSE | LOCALMFT | TRANSCODE_ONLY
    private const uint MftEnumAll = 0x3F;

    private static readonly string[] HeicBrands = ["heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1"];

    // judged by content; a TIFF counts as RAW only under a RAW name
    public static string? FormatOf(ReadOnlySpan<byte> head, string path)
    {
        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8))
        {
            var size = (int)Math.Min(head.Length, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head));
            var brands = new List<string>();
            for (var i = 8; i + 4 <= size; i += 4)
                if (i != 12) brands.Add(System.Text.Encoding.ASCII.GetString(head.Slice(i, 4)));
            if (brands.Contains("crx ")) return "RAW";
            if (brands.Contains("avif") || brands.Contains("avis")) return "AVIF";
            if (brands.Any(HeicBrands.Contains)) return "HEIC";
            return null;
        }
        if (head.StartsWith([(byte)0xFF, (byte)0x0A]) || head.StartsWith("\0\0\0\x0CJXL "u8))
            return "JPEG XL";
        if (head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)) return "WebP";
        if (head.StartsWith("FUJIFILMCCD-RAW"u8)) return "RAW";
        if ((head.StartsWith("II"u8) || head.StartsWith("MM"u8)) && RawPreview.IsRaw(path)) return "RAW";
        return null;
    }

    public static Codec[] Needs(string? format) => format switch
    {
        "HEIC" => [Codec.Heif, Codec.Hevc],
        "AVIF" => [Codec.Heif, Codec.Av1],
        "JPEG XL" => [Codec.Jxl],
        "RAW" => [Codec.Raw],
        "WebP" => [Codec.Webp],
        _ => [],
    };

    public static StoreExtension ExtensionFor(Codec codec) => codec switch
    {
        Codec.Heif => new("HEIF Image Extension", "9PMMSR1CGPWG"),
        Codec.Hevc => new("HEVC Video Extensions", "9NMZLZ57R3T7"),
        Codec.Av1 => new("AV1 Video Extension", "9MVZQVXJBQ9V"),
        Codec.Jxl => new("JPEG XL Image Extension", "9MZPRTH5C0TB"),
        Codec.Raw => new("Raw Image Extension", "9NCTDW2W1BH8"),
        _ => new("WebP Image Extension", "9PG2DK419DRG"),
    };

    // what Windows lacks to open the file the decoder failed on with error, null for a broken file
    public static MissingCodec? Missing(string path, int error)
    {
        byte[] head;
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            head = new byte[64];
            head = head[..RandomAccess.Read(file, head, 0)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return Missing(head, path, error, IsPresent);
    }

    // WIC finds no image decoder by itself; the video decoder under HEIF has to be looked up
    public static MissingCodec? Missing(ReadOnlySpan<byte> head, string path, int error, Func<Codec, bool> present)
    {
        var format = FormatOf(head, path);
        var noDecoder = error is ComponentNotFound or ComponentInitializeFailure;
        var missing = Needs(format).Where(c => IsVideo(c) ? !present(c) : noDecoder).Select(ExtensionFor).ToList();
        return missing.Count > 0 ? new MissingCodec(format!, missing) : null;
    }

    // whether Windows can decode the pixels under an image container it knows
    internal static bool HasVideo(string? format) => format switch
    {
        "HEIC" => Hevc || (Hevc = IsPresent(Codec.Hevc)),
        "AVIF" => Av1 || (Av1 = IsPresent(Codec.Av1)),
        _ => true,
    };

    // whether Windows opens pictures of this extension with what is installed now
    public static bool WindowsOpens(string extension)
    {
        byte[] sample = extension switch
        {
            ".jxl" => [0xFF, 0x0A, 0, 0],
            ".avif" => [0, 0, 0, 20, .. "ftypavif"u8, 0, 0, 0, 0, .. "avif"u8],
            _ => [0, 0, 0, 20, .. "ftypheic"u8, 0, 0, 0, 0, .. "heic"u8],
        };
        if (!HasVideo(FormatOf(sample, ""))) return false;
        nint stream = 0, decoder = 0;
        try
        {
            stream = Wic.CreateStream();
            fixed (byte* data = sample)
            {
                Wic.InitializeFromMemory(stream, data, (uint)sample.Length);
                decoder = Wic.CreateDecoder(stream);
            }
            return true;
        }
        catch (COMException e)
        {
            // an installed decoder complains about the sample itself
            return e.HResult is not (ComponentNotFound or ComponentInitializeFailure);
        }
        finally
        {
            Wic.Release(decoder);
            Wic.Release(stream);
        }
    }

    // a codec may be installed while the app runs, so only a yes is kept
    private static bool Hevc, Av1;

    public static bool IsPresent(Codec codec)
    {
        if (Hidden.Contains(codec)) return false;
        if (!IsVideo(codec)) return true;
        try
        {
            return HasVideoDecoder(codec == Codec.Hevc ? HevcSubtype : Av1Subtype);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // the error a decode fails with under the test switch, 0 when nothing it needs is hidden
    internal static int HiddenError(ReadOnlySpan<byte> head, string path)
    {
        if (Hidden.Count == 0) return 0;
        var hidden = Needs(FormatOf(head, path)).Where(Hidden.Contains).ToList();
        return hidden.Count == 0 ? 0 : hidden.Any(c => !IsVideo(c)) ? ComponentNotFound : Fail;
    }

    private static bool IsVideo(Codec codec) => codec is Codec.Hevc or Codec.Av1;

    private static bool HasVideoDecoder(Guid subtype)
    {
        var input = new TypeInfo(VideoMajor, subtype);
        nint* activates = null;
        uint count = 0;
        if (MFTEnumEx(VideoDecoder, MftEnumAll, &input, null, &activates, &count) < 0) return false;
        for (var i = 0; i < count; i++) Marshal.Release(activates[i]);
        Marshal.FreeCoTaskMem((nint)activates);
        return count > 0;
    }

    private static HashSet<Codec> ParseHidden(string? value)
    {
        var hidden = new HashSet<Codec>();
        foreach (var name in (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (Enum.TryParse<Codec>(name, ignoreCase: true, out var codec)) hidden.Add(codec);
        return hidden;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct TypeInfo(Guid major, Guid subtype)
    {
        public readonly Guid Major = major;
        public readonly Guid Subtype = subtype;
    }

    [LibraryImport("mfplat.dll")]
    private static partial int MFTEnumEx(Guid category, uint flags, TypeInfo* input, TypeInfo* output, nint** activates, uint* count);
}
