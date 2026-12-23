using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PlayerPlus.Imaging;

public enum PhotoOrientation : ushort
{
    Normal = 1,
    FlipHorizontal = 2,
    Rotate180 = 3,
    FlipVertical = 4,
    Transpose = 5,
    Rotate90 = 6,
    Transverse = 7,
    Rotate270 = 8,
}

public static class PhotoOrientations
{
    // a mirror first, then a clockwise turn, as the EXIF Orientation tag asks
    public static (bool Flip, int Angle) Transform(this PhotoOrientation orientation) => orientation switch
    {
        PhotoOrientation.FlipHorizontal => (true, 0),
        PhotoOrientation.Rotate180 => (false, 180),
        PhotoOrientation.FlipVertical => (true, 180),
        PhotoOrientation.Transpose => (true, 270),
        PhotoOrientation.Rotate90 => (false, 90),
        PhotoOrientation.Transverse => (true, 90),
        PhotoOrientation.Rotate270 => (false, 270),
        _ => (false, 0),
    };

    public static bool SwapsSides(this PhotoOrientation orientation) => orientation.Transform().Angle % 180 != 0;

    // the same photo turned on by quarter turns, clockwise when positive
    public static PhotoOrientation Rotated(this PhotoOrientation orientation, int quarterTurns)
    {
        var (flip, angle) = orientation.Transform();
        angle = ((angle + quarterTurns * 90) % 360 + 360) % 360;
        return Enum.GetValues<PhotoOrientation>().First(o => o.Transform() == (flip, angle));
    }
}

public sealed record PhotoThumbnail(int Width, int Height, byte[] Bgr32);

public sealed unsafe class PhotoSource : IDisposable
{
    private static readonly string[] OrientationQueries = ["System.Photo.Orientation", "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}"];

    private byte* data;
    private uint length;
    private nint stream, decoder, frame;
    private readonly bool vector;

    private PhotoSource(string? path, byte[]? file, string name = "")
    {
        try
        {
            length = path != null ? ReadFile(path) : Copy(file!);
            if (SpareDecoder.IsSvg(Bytes, path ?? name))
            {
                vector = true;
                (Width, Height) = SpareDecoder.VectorSize(Bytes);
                Orientation = PhotoOrientation.Normal;
                return;
            }
            var format = Codecs.FormatOf(Head, path ?? "");
            try
            {
                OpenWithWindows(path, format);
            }
            catch (COMException) when (SpareDecoder.Reads(format) && OpenSpare(format!))
            {
            }
            (Width, Height) = Wic.GetSize(frame);
            IsAnimated = AnimatedImage.Check(Bytes);
            // the spare decoder has turned the picture already
            var orientation = decoder == 0 ? (ushort)1 : Wic.ReadUShort(frame, OrientationQueries) ?? 1;
            Orientation = orientation is >= 1 and <= 8 ? (PhotoOrientation)orientation : PhotoOrientation.Normal;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private ReadOnlySpan<byte> Bytes => new(data, (int)length);

    private ReadOnlySpan<byte> Head => Bytes[..(int)Math.Min(length, 64)];

    private void OpenWithWindows(string? path, string? format)
    {
        if (path != null && Codecs.HiddenError(Head, path) is not 0 and var hidden)
            throw new COMException("The codec is hidden for a test.", hidden);
        // the image opens without its video codec and fails only at the pixels
        if (!Codecs.HasVideo(format)) throw new COMException("The video codec is missing.", unchecked((int)0x80004005));
        stream = Wic.CreateStream();
        Wic.InitializeFromMemory(stream, data, length);
        decoder = Wic.CreateDecoder(stream);
        frame = Wic.GetFrame(decoder);
        IsOpaque = Wic.ContainerFormat(decoder) == Wic.JpegContainer;
    }

    // false leaves Windows' own error, which names the missing extension
    private bool OpenSpare(string format)
    {
        CloseImage();
        try
        {
            using var picture = SpareDecoder.Picture(Bytes, format);
            IsOpaque = !picture.HasAlpha;
            frame = Wic.FromPixels(SpareDecoder.Bgra(picture), (int)picture.Width, (int)picture.Height, IsOpaque ? Wic.Bgr32 : Wic.Bgra32);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException or COMException)
        {
            return false;
        }
    }

    public static PhotoSource Open(string path) => new(path, null);

    public static PhotoSource Open(byte[] file, string name = "") => new(null, file, name);

    // pixel size as stored, before Orientation
    public int Width { get; }

    public int Height { get; }

    public PhotoOrientation Orientation { get; }

    public bool IsAnimated { get; }

    // JPEG decodes to Bgr32, the rest to premultiplied Bgra32 for transparency
    public bool IsOpaque { get; private set; }

    // the largest size that fits the box after Orientation, never above 100%
    public static (int Width, int Height) FitSize(int width, int height, PhotoOrientation orientation, int maxWidth, int maxHeight)
    {
        if (orientation.SwapsSides()) (maxWidth, maxHeight) = (maxHeight, maxWidth);
        var scale = Math.Min(1.0, Math.Min((double)maxWidth / width, (double)maxHeight / height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    // the EXIF thumbnail, cropped to the photo's shape: cameras pad 3:2 shots to 160 × 120
    public PhotoThumbnail? Thumbnail()
    {
        if (decoder == 0) return null;
        var thumb = Wic.Thumbnail(frame);
        if (thumb == 0) return null;
        nint converter = 0;
        try
        {
            converter = Wic.Convert(thumb, Wic.Bgr32);
            var (w, h) = Wic.GetSize(converter);
            if (w <= 0 || h <= 0) return null;
            int cw = w, ch = h;
            double want = (double)Width / Height, have = (double)w / h;
            if (Math.Abs(have - want) / want > 0.02)
            {
                if (have > want) cw = Math.Max(1, (int)Math.Round(h * want));
                else ch = Math.Max(1, (int)Math.Round(w / want));
            }
            var pixels = new byte[cw * 4 * ch];
            fixed (byte* p = pixels)
                Wic.CopyPixels(converter, (w - cw) / 2, (h - ch) / 2, cw, ch, p, cw * 4, pixels.Length);
            return new PhotoThumbnail(cw, ch, pixels);
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Wic.Release(converter);
            Wic.Release(thumb);
        }
    }

    // the whole photo scaled to width × height, as stored (Orientation is left to the view)
    public void CopyPixels(int width, int height, nint buffer, int stride, long bufferSize)
    {
        var scale = width != Width || height != Height;
        nint first = 0, second = 0;
        try
        {
            if (vector)
            {
                using var drawing = SpareDecoder.Draw(Bytes, width, height);
                first = Wic.FromPixels(SpareDecoder.Bgra(drawing), width, height, Wic.Bgra32);
                second = Wic.Convert(first, Wic.Pbgra32);
                Wic.CopyPixels(second, 0, 0, width, height, (byte*)buffer, stride, bufferSize);
                return;
            }
            // JPEG is scaled before conversion, so WIC can scale it inside the decoder; alpha is premultiplied before scaling
            if (IsOpaque)
            {
                if (scale) first = Wic.Scale(frame, width, height);
                second = Wic.Convert(scale ? first : frame, Wic.Bgr32);
            }
            else
            {
                first = Wic.Convert(frame, Wic.Pbgra32);
                if (scale) second = Wic.Scale(first, width, height);
            }
            var source = second != 0 ? second : first;
            Wic.CopyPixels(source, 0, 0, width, height, (byte*)buffer, stride, bufferSize);
        }
        finally
        {
            Wic.Release(second);
            Wic.Release(first);
        }
    }

    public void Dispose()
    {
        CloseImage();
        if (data != null) NativeMemory.Free(data);
        data = null;
    }

    private void CloseImage()
    {
        Wic.Release(frame);
        Wic.Release(decoder);
        Wic.Release(stream);
        frame = decoder = stream = 0;
    }

    // decoding from memory never locks the file
    private uint ReadFile(string path)
    {
        using SafeFileHandle file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, FileOptions.SequentialScan);
        var size = RandomAccess.GetLength(file);
        if (size == 0) throw new InvalidDataException("The file is empty.");
        if (size > int.MaxValue) throw new InvalidDataException("The file is too large.");
        data = (byte*)NativeMemory.Alloc((nuint)size);
        var read = 0;
        while (read < size)
        {
            var n = RandomAccess.Read(file, new Span<byte>(data + read, (int)size - read), read);
            if (n == 0) throw new EndOfStreamException();
            read += n;
        }
        return (uint)size;
    }

    private uint Copy(byte[] file)
    {
        if (file.Length == 0) throw new InvalidDataException("The file is empty.");
        data = (byte*)NativeMemory.Alloc((nuint)file.Length);
        file.CopyTo(new Span<byte>(data, file.Length));
        return (uint)file.Length;
    }
}
