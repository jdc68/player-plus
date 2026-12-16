using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PlayerPlus.App.Views;
using PlayerPlus.Imaging;

namespace PlayerPlus.App;

internal sealed class PhotoLoader
{
    private readonly Dispatcher dispatcher;
    private readonly AutoResetEvent wake = new(false);
    private readonly Lock gate = new();
    private Request? next;
    private volatile int version;

    public PhotoLoader(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        new Thread(Run) { IsBackground = true, Name = "Photo decode" }.Start();
    }

    // the preview (EXIF thumbnail) and then the frame in screen size; only the latest request counts
    public event Action<PhotoPicture>? Loaded;

    public event Action<string>? Failed;

    public void Load(string path, int maxWidth, int maxHeight) => Ask(path, maxWidth, maxHeight);

    // the first decode pays for JIT and the WIC codec, the background mode pays it ahead
    public void Prewarm() => Ask(null, 64, 64);

    public void Cancel()
    {
        lock (gate)
        {
            next = null;
            version++;
        }
    }

    private void Ask(string? path, int maxWidth, int maxHeight)
    {
        lock (gate) next = new Request(path, maxWidth, maxHeight, ++version);
        wake.Set();
    }

    private void Run()
    {
        while (true)
        {
            wake.WaitOne();
            Request? request;
            lock (gate)
            {
                request = next;
                next = null;
            }
            if (request != null) Decode(request);
        }
    }

    private void Decode(Request r)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            using var photo = r.Path != null ? PhotoSource.Open(r.Path) : PhotoSource.Open(SampleJpeg());
            if (r.Version != version) return;
            var opened = clock.Elapsed.TotalMilliseconds;

            if (photo.Thumbnail() is { } thumb && r.Version == version)
            {
                var small = BitmapSource.Create(thumb.Width, thumb.Height, 96, 96, PixelFormats.Bgr32, null, thumb.Bgr32, thumb.Width * 4);
                small.Freeze();
                Post(r, new PhotoPicture(r.Path ?? "", small, photo.Width, photo.Height, photo.Orientation, IsPreview: true));
            }
            var previewed = clock.Elapsed.TotalMilliseconds;
            if (r.Version != version) return;

            var (w, h) = PhotoSource.FitSize(photo.Width, photo.Height, photo.Orientation, r.MaxWidth, r.MaxHeight);
            var bitmap = new WriteableBitmap(w, h, 96, 96, photo.IsOpaque ? PixelFormats.Bgr32 : PixelFormats.Pbgra32, null);
            bitmap.Lock();
            try
            {
                photo.CopyPixels(w, h, bitmap.BackBuffer, bitmap.BackBufferStride, (long)bitmap.BackBufferStride * h);
                bitmap.AddDirtyRect(new Int32Rect(0, 0, w, h));
            }
            finally
            {
                bitmap.Unlock();
            }
            bitmap.Freeze();
            if (r.Path == null) return;
            PerfLog.Decoded(r.Path, photo.Width, photo.Height, w, h, opened, previewed, clock.Elapsed.TotalMilliseconds);
            Post(r, new PhotoPicture(r.Path, bitmap, photo.Width, photo.Height, photo.Orientation, IsPreview: false));
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidDataException
                                      or OutOfMemoryException or ArgumentException)
        {
            if (r.Path != null && r.Version == version) dispatcher.BeginInvoke(() => Failed?.Invoke(r.Path));
        }
    }

    private void Post(Request r, PhotoPicture picture)
    {
        if (r.Path == null) return;
        dispatcher.BeginInvoke(() =>
        {
            if (r.Version == version) Loaded?.Invoke(picture);
        });
    }

    // a small JPEG with an EXIF thumbnail, so the prewarm takes every step a camera photo takes
    private static byte[] SampleJpeg()
    {
        var pixels = new byte[64 * 4 * 48];
        var image = BitmapSource.Create(64, 48, 96, 96, PixelFormats.Bgr32, null, pixels, 64 * 4);
        var thumb = BitmapSource.Create(16, 12, 96, 96, PixelFormats.Bgr32, null, new byte[16 * 4 * 12], 16 * 4);
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)1);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image, thumb, meta, null));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }

    private sealed record Request(string? Path, int MaxWidth, int MaxHeight, int Version);
}
