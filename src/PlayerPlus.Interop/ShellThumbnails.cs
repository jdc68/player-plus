using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public sealed record ThumbnailPixels(int Width, int Height, byte[] Bgra, bool HasAlpha);

public static partial class ShellThumbnails
{
    private const int SIIGBF_BIGGERSIZEOK = 0x1;
    private const int SIIGBF_THUMBNAILONLY = 0x8;
    private const int DIB_RGB_COLORS = 0;

    // call from an STA thread
    // thumbnailOnly: no file type icon in place of a missing picture
    public static ThumbnailPixels? Get(string path, int size, bool thumbnailOnly = false)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, 0, ref iid, out var factory) != 0 || factory == null) return null;
        try
        {
            // without THUMBNAILONLY the shell may hand back the file type icon, e.g. for RAW not yet in its cache
            if (factory.GetImage(new SIZE(size, size), SIIGBF_BIGGERSIZEOK | SIIGBF_THUMBNAILONLY, out var hbitmap) != 0 || hbitmap == 0)
            {
                if (thumbnailOnly) return null;
                if (factory.GetImage(new SIZE(size, size), SIIGBF_BIGGERSIZEOK, out hbitmap) != 0 || hbitmap == 0) return null;
            }
            try
            {
                return Read(hbitmap);
            }
            finally
            {
                DeleteObject(hbitmap);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    private static unsafe ThumbnailPixels? Read(nint hbitmap)
    {
        BITMAP bm;
        if (GetObject(hbitmap, sizeof(BITMAP), &bm) == 0 || bm.Width <= 0 || bm.Height <= 0) return null;

        var header = new BITMAPINFOHEADER
        {
            Size = sizeof(BITMAPINFOHEADER),
            Width = bm.Width,
            Height = -bm.Height,
            Planes = 1,
            BitCount = 32,
        };
        var pixels = new byte[bm.Width * bm.Height * 4];
        var dc = GetDC(0);
        try
        {
            fixed (byte* p = pixels)
            {
                if (GetDIBits(dc, hbitmap, 0, (uint)bm.Height, p, &header, DIB_RGB_COLORS) == 0) return null;
            }
        }
        finally
        {
            ReleaseDC(0, dc);
        }

        // photo thumbnails often come with alpha all zero
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] == 0) continue;
            hasAlpha = true;
            break;
        }
        return new ThumbnailPixels(bm.Width, bm.Height, pixels, hasAlpha);
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out nint hbitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct SIZE(int Cx, int Cy);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int Type, Width, Height, WidthBytes;
        public ushort Planes, BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int Size, Width, Height;
        public ushort Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string path, nint bindContext, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory? item);

    [LibraryImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static unsafe partial int GetObject(nint obj, int size, void* buffer);

    [LibraryImport("gdi32.dll")]
    private static unsafe partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* bits, void* info, uint usage);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint obj);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hwnd, nint dc);
}
