using System.Runtime.InteropServices;

namespace PlayerPlus.Imaging;

internal static unsafe partial class Wic
{
    public static readonly Guid Bgr32 = new("6fddc324-4e03-4bfe-b185-3d77768dc90e");
    public static readonly Guid Pbgra32 = new("6fddc324-4e03-4bfe-b185-3d77768dc910");
    public static readonly Guid JpegContainer = new("19e4a5aa-5662-4fc5-a0c0-1758028e1057");
    private static readonly Guid ClsidFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid IidFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");

    private const uint CLSCTX_INPROC_SERVER = 1;
    private const uint COINIT_MULTITHREADED = 0;
    private const ushort VT_UI2 = 18;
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

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct WicRect(int X, int Y, int Width, int Height);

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
