using System.Runtime.InteropServices;

namespace PlayerPlus.Imaging;

internal static unsafe partial class Wic
{
    public static readonly Guid Bgr32 = new("6fddc324-4e03-4bfe-b185-3d77768dc90e");
    public static readonly Guid Bgra32 = new("6fddc324-4e03-4bfe-b185-3d77768dc90f");
    public static readonly Guid Pbgra32 = new("6fddc324-4e03-4bfe-b185-3d77768dc910");
    public static readonly Guid JpegContainer = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    private static readonly Guid ClsidFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid IidFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");

    private const uint CLSCTX_INPROC_SERVER = 1;
    private const uint COINIT_MULTITHREADED = 0;
    private const ushort VT_UI2 = 18;
    private const ushort VT_UI1 = 17;
    private const ushort VT_R4 = 4;
    private static readonly Guid IidBlockReader = new("feaa2a8d-b3f3-43e4-b25c-d1de990a1ae1");
    private static readonly Guid IidBlockWriter = new("08fb9676-b444-41e8-8dbe-6a53a542bff1");
    public const int InterpolationFant = 3;

    private static readonly Lock Gate = new();
    private static nint factory;

    [ThreadStatic]
    private static bool comReady;

    public static nint Factory
    {
        get
        {
            if (!comReady)
            {
                // fails harmlessly on an STA thread, WIC objects are free-threaded
                CoInitializeEx(0, COINIT_MULTITHREADED);
                comReady = true;
            }
            lock (Gate)
            {
                if (factory == 0) Check(CoCreateInstance(ClsidFactory, 0, CLSCTX_INPROC_SERVER, IidFactory, out factory));
                return factory;
            }
        }
    }

    public static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    public static void Release(nint unknown)
    {
        if (unknown != 0) Marshal.Release(unknown);
    }

    // raw vtables: the built-in COM wrappers crashed in CopyPixels (spike 0.5)
    private static void** Vtbl(nint unknown) => *(void***)unknown;

    public static nint CreateStream()
    {
        nint f = Factory, stream;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(f)[14])(f, &stream));
        return stream;
    }

    public static void InitializeFromMemory(nint stream, byte* data, uint size) =>
        Check(((delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)Vtbl(stream)[16])(stream, data, size));

    public static nint CreateDecoder(nint stream)
    {
        nint f = Factory, decoder;
        // WICDecodeMetadataCacheOnDemand
        Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint*, int>)Vtbl(f)[4])(f, stream, null, 0, &decoder));
        return decoder;
    }

    public static Guid ContainerFormat(nint decoder)
    {
        Guid format;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Vtbl(decoder)[5])(decoder, &format));
        return format;
    }

    public static nint GetFrame(nint decoder)
    {
        nint frame;
        Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Vtbl(decoder)[13])(decoder, 0, &frame));
        return frame;
    }

    public static (int Width, int Height) GetSize(nint source)
    {
        uint w, h;
        Check(((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Vtbl(source)[3])(source, &w, &h));
        return ((int)w, (int)h);
    }

    public static void CopyPixels(nint source, int x, int y, int width, int height, byte* buffer, int stride, long bufferSize)
    {
        if ((long)stride * height > bufferSize) throw new ArgumentException("The buffer is too small.");
        var rect = new WicRect(x, y, width, height);
        Check(((delegate* unmanaged[Stdcall]<nint, WicRect*, uint, uint, byte*, int>)Vtbl(source)[7])(
            source, &rect, (uint)stride, (uint)Math.Min(bufferSize, uint.MaxValue), buffer));
    }

    // 0 when the frame has none
    public static nint Thumbnail(nint frame)
    {
        nint thumb;
        return ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(frame)[10])(frame, &thumb) < 0 ? 0 : thumb;
    }

    public static nint Convert(nint source, Guid format)
    {
        nint f = Factory, converter;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(f)[10])(f, &converter));
        try
        {
            // no dither, no palette, custom palette type
            Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint, double, int, int>)Vtbl(converter)[8])(
                converter, source, &format, 0, 0, 0.0, 0));
            return converter;
        }
        catch
        {
            Release(converter);
            throw;
        }
    }

    public static nint Scale(nint source, int width, int height)
    {
        nint f = Factory, scaler;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(f)[11])(f, &scaler));
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, int, int>)Vtbl(scaler)[8])(
                scaler, source, (uint)width, (uint)height, InterpolationFant));
            return scaler;
        }
        catch
        {
            Release(scaler);
            throw;
        }
    }

    // a ushort metadata value by WIC query, null if the frame has none
    public static ushort? ReadUShort(nint frame, ReadOnlySpan<string> queries)
    {
        nint reader;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(frame)[8])(frame, &reader) < 0 || reader == 0) return null;
        try
        {
            foreach (var query in queries)
            {
                var value = default(PropVariant);
                fixed (char* name = query)
                {
                    if (((delegate* unmanaged[Stdcall]<nint, char*, PropVariant*, int>)Vtbl(reader)[5])(reader, name, &value) < 0) continue;
                }
                try
                {
                    if (value.Type == VT_UI2) return value.UShort;
                }
                finally
                {
                    PropVariantClear(&value);
                }
            }
            return null;
        }
        finally
        {
            Release(reader);
        }
    }

    public static uint FrameCount(nint decoder)
    {
        uint count;
        Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Vtbl(decoder)[12])(decoder, &count));
        return count;
    }

    public static Guid PixelFormat(nint source)
    {
        Guid format;
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Vtbl(source)[4])(source, &format));
        return format;
    }

    public static (double X, double Y) Resolution(nint source)
    {
        double x, y;
        Check(((delegate* unmanaged[Stdcall]<nint, double*, double*, int>)Vtbl(source)[5])(source, &x, &y));
        return (x, y);
    }

    // 0 when the format has no encoder here
    public static nint CreateEncoder(Guid container)
    {
        nint f = Factory, encoder;
        return ((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Vtbl(f)[8])(f, &container, null, &encoder) < 0 ? 0 : encoder;
    }

    // decoded once into memory; a turn reads columns, a decoder would start over for each
    public static nint InMemory(nint source)
    {
        nint f = Factory, bitmap;
        // WICBitmapCacheOnLoad
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)Vtbl(f)[18])(f, source, 2, &bitmap));
        return bitmap;
    }

    // a copy of the pixels
    public static nint FromPixels(byte[] pixels, int width, int height, Guid format)
    {
        nint f = Factory, bitmap;
        fixed (byte* p = pixels)
            Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, Guid*, uint, uint, byte*, nint*, int>)Vtbl(f)[20])(
                f, (uint)width, (uint)height, &format, (uint)width * 4, (uint)pixels.Length, p, &bitmap));
        return bitmap;
    }

    // WICBitmapTransformOptions: 1, 2, 3 quarter turns clockwise, 8 mirror left to right
    public static nint FlipRotate(nint source, int options)
    {
        nint f = Factory, rotator;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(f)[13])(f, &rotator));
        try
        {
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int, int>)Vtbl(rotator)[8])(rotator, source, options));
            return rotator;
        }
        catch
        {
            Release(rotator);
            throw;
        }
    }

    // 1, 2, 4 and 8 bpp indexed
    public static bool IsIndexed(Guid format)
    {
        var bytes = format.ToByteArray();
        var last = bytes[15];
        bytes[15] = 0;
        return last is >= 1 and <= 4 && new Guid(bytes) == new Guid("6fddc324-4e03-4bfe-b185-3d77768dc900");
    }

    // 0 when the source has no palette
    public static nint Palette(nint source)
    {
        nint f = Factory, palette;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(f)[9])(f, &palette));
        if (((delegate* unmanaged[Stdcall]<nint, nint, int>)Vtbl(source)[6])(source, palette) >= 0) return palette;
        Release(palette);
        return 0;
    }

    public static nint[] ColorContexts(nint frame)
    {
        uint count;
        if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)Vtbl(frame)[9])(frame, 0, null, &count) < 0 || count == 0) return [];
        var contexts = new nint[count];
        nint f = Factory;
        for (var i = 0; i < count; i++)
        {
            nint context;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(f)[15])(f, &context));
            contexts[i] = context;
        }
        fixed (nint* array = contexts)
        {
            if (((delegate* unmanaged[Stdcall]<nint, uint, nint*, uint*, int>)Vtbl(frame)[9])(frame, count, array, &count) < 0)
            {
                foreach (var c in contexts) Release(c);
                return [];
            }
        }
        return contexts;
    }

    // a new file, written over if it exists
    public static nint FileStream(string path)
    {
        var stream = CreateStream();
        fixed (char* name = path)
        {
            // GENERIC_WRITE
            var hr = ((delegate* unmanaged[Stdcall]<nint, char*, uint, int>)Vtbl(stream)[15])(stream, name, 0x40000000);
            if (hr < 0)
            {
                Release(stream);
                Check(hr);
            }
        }
        return stream;
    }

    public static void EncoderInitialize(nint encoder, nint stream) =>
        // WICBitmapEncoderNoCache
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int, int>)Vtbl(encoder)[3])(encoder, stream, 2));

    public static (nint Frame, nint Options) NewFrame(nint encoder)
    {
        nint frame, options;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, nint*, int>)Vtbl(encoder)[10])(encoder, &frame, &options));
        return (frame, options);
    }

    public static void Commit(nint encoderOrFrame, int slot) =>
        Check(((delegate* unmanaged[Stdcall]<nint, int>)Vtbl(encoderOrFrame)[slot])(encoderOrFrame));

    public const int EncoderCommit = 11;
    public const int FrameCommit = 12;

    // false when the encoder doesn't know the option
    public static bool SetOption(nint options, string name, float? single = null, byte? small = null)
    {
        if (options == 0) return false;
        var bag = default(PropBag2);
        var value = default(Variant);
        if (single is { } f)
        {
            value.Type = VT_R4;
            value.Single = f;
        }
        else
        {
            value.Type = VT_UI1;
            value.Byte = small ?? 0;
        }
        fixed (char* n = name)
        {
            // PROPBAG2_TYPE_DATA
            bag.Type = 1;
            bag.VarType = value.Type;
            bag.Name = n;
            return ((delegate* unmanaged[Stdcall]<nint, uint, PropBag2*, Variant*, int>)Vtbl(options)[4])(options, 1, &bag, &value) >= 0;
        }
    }

    public static void FrameInitialize(nint frame, nint options) =>
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Vtbl(frame)[3])(frame, options));

    public static void SetSize(nint frame, int width, int height) =>
        Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Vtbl(frame)[4])(frame, (uint)width, (uint)height));

    public static void SetResolution(nint frame, double x, double y) =>
        Check(((delegate* unmanaged[Stdcall]<nint, double, double, int>)Vtbl(frame)[5])(frame, x, y));

    // the encoder may answer with the nearest format it can write
    public static Guid SetPixelFormat(nint frame, Guid format)
    {
        Check(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Vtbl(frame)[6])(frame, &format));
        return format;
    }

    public static bool SetColorContexts(nint frame, nint[] contexts)
    {
        fixed (nint* array = contexts)
            return ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Vtbl(frame)[7])(frame, (uint)contexts.Length, array) >= 0;
    }

    public static void SetPalette(nint frame, nint palette) =>
        Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Vtbl(frame)[8])(frame, palette));

    public static void WriteSource(nint frame, nint source) =>
        Check(((delegate* unmanaged[Stdcall]<nint, nint, WicRect*, int>)Vtbl(frame)[11])(frame, source, null));

    // all metadata blocks of the decoded frame go into the new one as they are
    public static bool CopyMetadata(nint from, nint to)
    {
        nint reader = 0, writer = 0;
        try
        {
            if (Marshal.QueryInterface(from, IidBlockReader, out reader) < 0) return false;
            if (Marshal.QueryInterface(to, IidBlockWriter, out writer) < 0) return false;
            return ((delegate* unmanaged[Stdcall]<nint, nint, int>)Vtbl(writer)[7])(writer, reader) >= 0;
        }
        finally
        {
            Release(writer);
            Release(reader);
        }
    }

    // sets a ushort where the frame already has one; false when none of the queries is there
    public static bool WriteUShort(nint frame, ReadOnlySpan<string> queries, ushort value)
    {
        nint writer;
        if (((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(frame)[13])(frame, &writer) < 0 || writer == 0) return false;
        try
        {
            var done = false;
            foreach (var query in queries)
            {
                fixed (char* name = query)
                {
                    var old = default(PropVariant);
                    if (((delegate* unmanaged[Stdcall]<nint, char*, PropVariant*, int>)Vtbl(writer)[5])(writer, name, &old) < 0) continue;
                    var type = old.Type;
                    PropVariantClear(&old);
                    if (type != VT_UI2) continue;
                    var set = default(PropVariant);
                    set.Type = VT_UI2;
                    set.UShort = value;
                    if (((delegate* unmanaged[Stdcall]<nint, char*, PropVariant*, int>)Vtbl(writer)[7])(writer, name, &set) >= 0) done = true;
                }
            }
            return done;
        }
        finally
        {
            Release(writer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct WicRect(int X, int Y, int Width, int Height);

    [StructLayout(LayoutKind.Sequential)]
    private struct PropBag2
    {
        public uint Type;
        public ushort VarType;
        public ushort ClipFormat;
        public uint Hint;
        public char* Name;
        public Guid Clsid;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public float Single;
        [FieldOffset(8)] public byte Byte;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort Type;
        private readonly ushort reserved1, reserved2, reserved3;
        public ushort UShort;
        private readonly ushort pad1;
        private readonly uint pad2;
        private readonly nint pad3;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint flags);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint instance);

    [LibraryImport("ole32.dll")]
    private static partial int PropVariantClear(PropVariant* value);
}
