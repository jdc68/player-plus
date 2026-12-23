using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace PlayerPlus.Thumbnails;

[ComImport, Guid("e357fccd-a995-4576-b01f-234630154e96"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IThumbnailProvider
{
    [PreserveSig]
    int GetThumbnail(uint size, out nint bitmap, out int alpha);
}

[ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IInitializeWithStream
{
    [PreserveSig]
    int Initialize(IStream stream, uint mode);
}

// the shell runs it in a process of its own because it takes a stream, not a path
[ComVisible(true), Guid(ClassId), ClassInterface(ClassInterfaceType.None)]
public sealed partial class ThumbnailProvider : IThumbnailProvider, IInitializeWithStream
{
    // keep in sync with ThumbnailHandlers.cs
    public const string ClassId = "0e205299-aae6-483f-8b5d-96a25049482a";
    private const int Fail = unchecked((int)0x80004005);
    private const int Argb = 2;

    private IStream? stream;

    public int Initialize(IStream source, uint mode)
    {
        stream = source;
        return 0;
    }

    public int GetThumbnail(uint size, out nint bitmap, out int alpha)
    {
        bitmap = 0;
        alpha = Argb;
        if (stream == null) return Fail;
        try
        {
            using var file = new ShellStream(stream);
            if (ThumbnailMaker.Make(file, (int)Math.Clamp(size, 16, 2048)) is not { } picture) return Fail;
            bitmap = Bitmap(picture.Width, picture.Height, picture.Bgr32);
            return bitmap == 0 ? Fail : 0;
        }
        catch (Exception)
        {
            // the shell shows the file's icon instead
            return Fail;
        }
        finally
        {
            Marshal.ReleaseComObject(stream);
            stream = null;
        }
    }

    private static unsafe nint Bitmap(int width, int height, byte[] pixels)
    {
        var header = new BitmapInfoHeader { Size = sizeof(BitmapInfoHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        void* bits;
        var bitmap = CreateDIBSection(0, &header, 0, &bits, 0, 0);
        if (bitmap != 0) pixels.CopyTo(new Span<byte>(bits, pixels.Length));
        return bitmap;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public ushort Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [LibraryImport("gdi32.dll")]
    private static unsafe partial nint CreateDIBSection(nint dc, BitmapInfoHeader* info, uint usage, void** bits, nint section, uint offset);

    private sealed unsafe class ShellStream(IStream source) : Stream
    {
        private long position;

        public override long Length { get; } = Size(source);

        public override long Position
        {
            get => position;
            set
            {
                source.Seek(value, 0, 0);
                position = value;
            }
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override int Read(byte[] buffer, int offset, int count)
        {
            var target = offset == 0 ? buffer : new byte[count];
            int read;
            source.Read(target, count, (nint)(&read));
            if (offset != 0) target.AsSpan(0, read).CopyTo(buffer.AsSpan(offset));
            position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => position + offset, _ => Length + offset };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private static long Size(IStream stream)
        {
            // STATFLAG_NONAME
            stream.Stat(out var stat, 1);
            return stat.cbSize;
        }
    }
}
