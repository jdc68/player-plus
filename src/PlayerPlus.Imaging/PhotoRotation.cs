namespace PlayerPlus.Imaging;

public enum RotationSave
{
    // JPEG: only the Orientation tag changes
    Tag,
    // pixels turned and written again, nothing lost
    Lossless,
    // written again at the highest quality, a little may be lost
    Lossy,
    NoEncoder,
    Animated,
}

public sealed record RotationPlan(RotationSave Kind, string Format, string Extension);

public static unsafe class PhotoRotation
{
    private static readonly Guid Png = new("1b7cfaf4-713f-473c-bbcd-6137425faeaf");
    private static readonly Guid Bmp = new("0af1d87e-fcfe-4188-bdeb-a7906471cbe3");
    private static readonly Guid Tiff = new("163bcc30-e2e9-4f0b-961d-a3e9fdb788a3");
    private static readonly Guid Gif = new("1f8a5601-7d4d-4cbd-9c82-1bc8d4eeb9a5");
    private static readonly Guid Heif = new("e1e62521-6787-405b-a339-500715b5763f");
    private static readonly Guid Webp = new("e094b0e2-67f2-45b3-b0ea-115337ca7cbf");
    private static readonly Guid Jxl = new("fec14e3f-427a-4736-aae6-27ed84f69322");
    private static readonly Guid Raw = new("fe99ce60-f19c-433c-a3ae-00acefa9ca21");

    private static readonly string[] OrientationQueries = ["/ifd/{ushort=274}", "/app1/ifd/{ushort=274}", "/eXIf/ifd/{ushort=274}"];

    // WICHeifCompressionOption
    private const byte HeifAv1 = 3;
    private const byte HeifHevc = 2;

    private sealed record Format(string Name, RotationSave Kind, string[] Extensions);

    private static Format Describe(Guid container, bool avif) =>
        container == Png ? new("PNG", RotationSave.Lossless, [".png"])
        : container == Bmp ? new("BMP", RotationSave.Lossless, [".bmp", ".dib"])
        : container == Tiff ? new("TIFF", RotationSave.Lossless, [".tif", ".tiff"])
        : container == Gif ? new("GIF", RotationSave.Lossless, [".gif"])
        : container == Heif ? avif ? new("AVIF", RotationSave.Lossy, [".avif"]) : new("HEIC", RotationSave.Lossy, [".heic", ".heif"])
        : container == Jxl ? new("JPEG XL", RotationSave.Lossy, [".jxl"])
        : container == Webp ? new("WebP", RotationSave.NoEncoder, [".webp"])
        : container == Raw ? new("RAW", RotationSave.NoEncoder, [])
        : new("", RotationSave.NoEncoder, []);

    // what Save rotation would do with the file, judged by its content, not its name
    public static RotationPlan Plan(string path)
    {
        if (JpegOrientation.HoldsJpeg(path)) return new(RotationSave.Tag, "JPEG", Extension(path, [".jpg", ".jpeg", ".jpe", ".jfif"]));
        var file = File.ReadAllBytes(path);
        return Plan(file, path);
    }

    private static RotationPlan Plan(byte[] file, string path)
    {
        using var image = Decoded.Open(file);
        var format = Describe(image.Container, IsAvif(file));
        if (format.Name.Length == 0) format = format with { Name = Path.GetExtension(path).TrimStart('.').ToUpperInvariant() };
        var extension = Extension(path, format.Extensions);
        if (format.Kind == RotationSave.NoEncoder) return new(RotationSave.NoEncoder, format.Name, extension);
        if (Wic.FrameCount(image.Decoder) > 1) return new(RotationSave.Animated, format.Name, extension);
        var encoder = Wic.CreateEncoder(image.Container);
        if (encoder == 0) return new(RotationSave.NoEncoder, format.Name, extension);
        Wic.Release(encoder);
        return new(format.Kind, format.Name, extension);
    }

    // the file's own extension when it fits the content, else the usual one
    private static string Extension(string path, string[] extensions)
    {
        var own = Path.GetExtension(path);
        if (extensions.Contains(own, StringComparer.OrdinalIgnoreCase)) return own;
        return extensions.Length > 0 ? extensions[0] : own;
    }

    // writes the turned photo and returns its path: the file itself, or a new copy next to it
    public static string Save(string path, PhotoOrientation orientation, bool copy)
    {
        var plan = Plan(path);
        if (plan.Kind == RotationSave.Tag)
        {
            if (copy) return JpegOrientation.WriteCopy(path, orientation);
            JpegOrientation.Write(path, orientation);
            return path;
        }
        if (plan.Kind is RotationSave.NoEncoder or RotationSave.Animated) throw new NotSupportedException($"Can't write {plan.Format} here.");

        var modified = File.GetLastWriteTimeUtc(path);
        // the old file stays whole until the new one is complete and read back
        var temp = Path.Combine(Path.GetDirectoryName(path) ?? "", $".{Path.GetFileName(path)}.{Environment.ProcessId}.tmp");
        try
        {
            Encode(File.ReadAllBytes(path), orientation, temp);
            if (copy) return PlaceNew(path, plan.Extension, target => File.Move(temp, target), modified);
            File.Replace(temp, path, null, ignoreMetadataErrors: true);
            return path;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    // the photo as it looks with the orientation applied, stored upright with the tag at 1
    public static byte[] Rotated(byte[] file, PhotoOrientation orientation)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"playerplus-turn-{Guid.NewGuid():N}.tmp");
        try
        {
            Encode(file, orientation, temp);
            return File.ReadAllBytes(temp);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    // straight to a file: a memory stream grows by copying and made a 24 MP TIFF take 20 s
    private static void Encode(byte[] file, PhotoOrientation orientation, string output)
    {
        using var image = Decoded.Open(file);
        if (Wic.FrameCount(image.Decoder) > 1) throw new NotSupportedException("Animated images are not turned.");
        var avif = IsAvif(file);
        var format = Describe(image.Container, avif);
        if (format.Kind is not (RotationSave.Lossless or RotationSave.Lossy)) throw new NotSupportedException($"Can't write {format.Name} here.");

        var frame = image.Frame;
        var (flip, angle) = orientation.Transform();
        nint loaded = 0, flipped = 0, turned = 0, ready = 0, converted = 0, encoder = 0, stream = 0, target = 0, options = 0, palette = 0;
        nint[] contexts = [];
        int width, height;
        try
        {
            var source = loaded = Wic.InMemory(frame);
            if (flip) source = flipped = Wic.FlipRotate(source, 8);
            if (angle != 0) source = turned = Wic.FlipRotate(source, angle / 90);
            // encoders pull rows in small strips, each one would turn again
            if (flip || angle != 0) source = ready = Wic.InMemory(source);
            (width, height) = Wic.GetSize(source);
            var (dpiX, dpiY) = Wic.Resolution(frame);
            if (orientation.SwapsSides()) (dpiX, dpiY) = (dpiY, dpiX);

            encoder = Wic.CreateEncoder(image.Container);
            if (encoder == 0) throw new NotSupportedException($"No {format.Name} encoder here.");
            stream = Wic.FileStream(output);
            Wic.EncoderInitialize(encoder, stream);
            (target, options) = Wic.NewFrame(encoder);
            if (format.Kind == RotationSave.Lossy) Wic.SetOption(options, "ImageQuality", single: 1f);
            if (image.Container == Heif) Wic.SetOption(options, "HeifCompressionMethod", small: avif ? HeifAv1 : HeifHevc);
            Wic.FrameInitialize(target, options);
            Wic.SetSize(target, width, height);
            if (dpiX > 0 && dpiY > 0) Wic.SetResolution(target, dpiX, dpiY);

            var pixelFormat = Wic.PixelFormat(source);
            var accepted = Wic.SetPixelFormat(target, pixelFormat);
            if (accepted != pixelFormat) source = converted = Wic.Convert(source, accepted);
            if (Wic.IsIndexed(accepted))
            {
                palette = Wic.Palette(frame);
                if (palette != 0) Wic.SetPalette(target, palette);
            }
            contexts = Wic.ColorContexts(frame);
            if (contexts.Length > 0) Wic.SetColorContexts(target, contexts);
            if (Wic.CopyMetadata(frame, target)) Wic.WriteUShort(target, OrientationQueries, 1);

            try
            {
                Wic.WriteSource(target, source);
                Wic.Commit(target, Wic.FrameCommit);
                Wic.Commit(encoder, Wic.EncoderCommit);
            }
            // reading AVIF is common, writing it needs an AV1 encoder
            catch (System.Runtime.InteropServices.COMException) when (avif)
            {
                throw new NotSupportedException("No AVIF encoder here.");
            }
        }
        finally
        {
            foreach (var c in contexts) Wic.Release(c);
            Wic.Release(palette);
            Wic.Release(options);
            Wic.Release(target);
            // closes the file
            Wic.Release(stream);
            Wic.Release(encoder);
            Wic.Release(converted);
            Wic.Release(ready);
            Wic.Release(turned);
            Wic.Release(flipped);
            Wic.Release(loaded);
        }

        // must read back before it takes the place of anything
        Span<byte> head = stackalloc byte[12];
        using (var written = File.OpenRead(output)) written.ReadAtLeast(head, 12, throwOnEndOfStream: false);
        if (avif && !IsAvif(head)) throw new NotSupportedException("No AVIF encoder here.");
        using var check = PhotoSource.Open(output);
        if (check.Orientation != PhotoOrientation.Normal || check.Width != width || check.Height != height)
            throw new InvalidDataException("The turned photo did not read back.");
    }

    public static string CopyPath(string path, int n = 1, string? extension = null)
    {
        var name = Path.GetFileNameWithoutExtension(path) + (n == 1 ? " (rotated)" : $" (rotated {n})") + (extension ?? Path.GetExtension(path));
        return Path.Combine(Path.GetDirectoryName(path) ?? "", name);
    }

    // a free name next to the original, never over an existing file
    internal static string PlaceNew(string path, string extension, Action<string> place, DateTime modified)
    {
        for (var n = 1; ; n++)
        {
            var copy = CopyPath(path, n, extension);
            try
            {
                place(copy);
                // like an Explorer copy, so it sorts next to the original
                File.SetLastWriteTimeUtc(copy, modified);
                return copy;
            }
            catch (IOException) when (File.Exists(copy) && n < 1000)
            {
            }
        }
    }

    // HEIF and AVIF share a container, the brand tells them apart
    private static bool IsAvif(ReadOnlySpan<byte> file) =>
        file.Length >= 12 && file[4..8].SequenceEqual("ftyp"u8) && (file[8..12].SequenceEqual("avif"u8) || file[8..12].SequenceEqual("avis"u8));

    private sealed class Decoded : IDisposable
    {
        private byte* data;
        private nint stream;

        public nint Decoder { get; private set; }
        public nint Frame { get; private set; }
        public Guid Container { get; private set; }

        public static Decoded Open(byte[] file)
        {
            if (file.Length == 0) throw new InvalidDataException("The file is empty.");
            var d = new Decoded();
            try
            {
                d.data = (byte*)System.Runtime.InteropServices.NativeMemory.Alloc((nuint)file.Length);
                file.CopyTo(new Span<byte>(d.data, file.Length));
                d.stream = Wic.CreateStream();
                Wic.InitializeFromMemory(d.stream, d.data, (uint)file.Length);
                d.Decoder = Wic.CreateDecoder(d.stream);
                d.Container = Wic.ContainerFormat(d.Decoder);
                d.Frame = Wic.GetFrame(d.Decoder);
                return d;
            }
            catch
            {
                d.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            Wic.Release(Frame);
            Wic.Release(Decoder);
            Wic.Release(stream);
            Frame = Decoder = stream = 0;
            if (data != null) System.Runtime.InteropServices.NativeMemory.Free(data);
            data = null;
        }
    }
}
