using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayerPlus.Spikes.Photo;

// decode with JPEG DCT scaling through IWICBitmapSourceTransform
internal static class Wic
{
    private static readonly Guid ClsidFactory = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid Bgr24 = new("6fddc324-4e03-4bfe-b185-3d77768dc90c");
    private static readonly Guid IidSourceTransform = new("3b16811b-6a43-4ec9-b713-3d5a0c13b940");
    private static readonly Guid Bgr32 = new("6fddc324-4e03-4bfe-b185-3d77768dc90e");

    public static unsafe BitmapSource DecodeScaled(string path, int fullWidth, int fullHeight, int minWidth, out int factor)
    {
        var factory = (IWICImagingFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(ClsidFactory)!)!;
        IWICBitmapDecoder? decoder = null;
        nint frame = 0, transform = 0;
        try
        {
            Marshal.ThrowExceptionForHR(factory.CreateDecoderFromFilename(path, 0, 0x80000000, 0, out decoder));
            Marshal.ThrowExceptionForHR(decoder.GetFrame(0, out var framePtr));
            frame = framePtr;
            var iid = IidSourceTransform;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(framePtr, in iid, out var t));
            transform = t;
            var vtbl = *(nint**)t;
            var copyPixels = (delegate* unmanaged[Stdcall]<nint, WicRect*, uint, uint, Guid*, int, uint, uint, byte*, int>)vtbl[3];
            var closestSize = (delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)vtbl[4];
            var closestFormat = (delegate* unmanaged[Stdcall]<nint, Guid*, int>)vtbl[5];

            uint w = (uint)fullWidth, h = (uint)fullHeight;
            factor = 1;
            foreach (var f in new[] { 8, 4, 2 })
            {
                uint cw = (uint)((fullWidth + f - 1) / f), ch = (uint)((fullHeight + f - 1) / f);
                if (cw < minWidth) continue;
                uint tw = cw, th = ch;
                Marshal.ThrowExceptionForHR(closestSize(t, &tw, &th));
                if (tw == cw && th == ch) { w = cw; h = ch; factor = f; break; }
            }

            var format = Bgr32;
            Marshal.ThrowExceptionForHR(closestFormat(t, &format));
            var bpp = format == Bgr24 ? 3 : 4;
            var stride = (int)((w * bpp + 3) & ~3u);
            var buffer = new byte[stride * h];
            var rect = new WicRect(0, 0, (int)w, (int)h);
            fixed (byte* p = buffer)
                Marshal.ThrowExceptionForHR(copyPixels(t, &rect, w, h, &format, 0, (uint)stride, (uint)buffer.Length, p));
            var bmp = BitmapSource.Create((int)w, (int)h, 96, 96, bpp == 3 ? PixelFormats.Bgr24 : PixelFormats.Bgr32, null, buffer, stride);
            bmp.Freeze();
            return bmp;
        }
        finally
        {
            if (transform != 0) Marshal.Release(transform);
            if (frame != 0) Marshal.Release(frame);
            if (decoder != null) Marshal.ReleaseComObject(decoder);
            Marshal.ReleaseComObject(factory);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct WicRect(int X, int Y, int Width, int Height);

    [ComImport, Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICImagingFactory
    {
        [PreserveSig] int CreateDecoderFromFilename([MarshalAs(UnmanagedType.LPWStr)] string name, nint vendor, uint access, int options, out IWICBitmapDecoder decoder);
    }

    [ComImport, Guid("9edde9e7-8dee-47ea-99df-e6faf2ed44bf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapDecoder
    {
        void QueryCapability();
        void Initialize();
        void GetContainerFormat();
        void GetDecoderInfo();
        void CopyPalette();
        void GetMetadataQueryReader();
        void GetPreview();
        void GetColorContexts();
        void GetThumbnail();
        void GetFrameCount();
        [PreserveSig] int GetFrame(uint index, out nint frame);
    }
}
