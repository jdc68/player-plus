using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPlus.Imaging;

namespace PlayerPlus.App;

internal sealed record PreparedPicture(int Width, int Height, byte[] Dib, byte[]? Png);

internal static class PictureClipboard
{
    // every pixel of the photo, turned as on screen; a RAW Windows can't decode gives the camera's JPEG
    public static PreparedPicture Prepare(string path, PhotoOrientation orientation, bool cameraPreview)
    {
        BitmapSource source;
        if (cameraPreview)
        {
            var jpeg = RawPreview.Read(path) ?? throw new InvalidDataException("No preview inside.");
            using var embedded = PhotoSource.Open(jpeg.Bytes);
            source = Full(embedded);
        }
        else
        {
            using var photo = PhotoSource.Open(path);
            source = Full(photo);
        }
        var turned = new FormatConvertedBitmap(Turned(source, orientation), PixelFormats.Bgra32, null, 0);
        int w = turned.PixelWidth, h = turned.PixelHeight;
        var pixels = new byte[(long)w * 4 * h];
        turned.CopyPixels(pixels, w * 4, 0);
        // only a picture with see-through pixels needs PNG, Paint and Telegram read the DIB
        var png = source.Format != PixelFormats.Bgr32 && HasAlpha(pixels) ? Png(pixels, w, h) : null;
        return new PreparedPicture(w, h, Dib.FromBgra(pixels, w, h), png);
    }

    public static bool Put(PreparedPicture picture)
    {
        var data = new DataObject();
        data.SetData(DataFormats.Dib, new MemoryStream(picture.Dib), false);
        if (picture.Png != null) data.SetData("PNG", new MemoryStream(picture.Png), false);
        return FileActions.Put(data);
    }

    private static unsafe BitmapSource Full(PhotoSource photo)
    {
        var stride = photo.Width * 4;
        var size = (long)stride * photo.Height;
        if (size > int.MaxValue) throw new InvalidDataException("The photo is too large to copy.");
        var buffer = NativeMemory.Alloc((nuint)size);
        try
        {
            photo.CopyPixels(photo.Width, photo.Height, (nint)buffer, stride, size);
            var bitmap = BitmapSource.Create(photo.Width, photo.Height, 96, 96, photo.IsOpaque ? PixelFormats.Bgr32 : PixelFormats.Pbgra32,
                null, (nint)buffer, (int)size, stride);
            bitmap.Freeze();
            return bitmap;
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
    }

    private static BitmapSource Turned(BitmapSource source, PhotoOrientation orientation)
    {
        var (flip, angle) = orientation.Transform();
        if (!flip && angle == 0) return source;
        var turn = new TransformGroup();
        if (flip) turn.Children.Add(new ScaleTransform(-1, 1));
        if (angle != 0) turn.Children.Add(new RotateTransform(angle));
        return new TransformedBitmap(source, turn);
    }

    private static bool HasAlpha(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
            if (bgra[i] != 255) return true;
        return false;
    }

    private static byte[] Png(byte[] bgra, int w, int h)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4)));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
