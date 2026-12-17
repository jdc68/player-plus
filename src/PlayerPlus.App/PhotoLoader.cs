using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PlayerPlus.App.Views;
using PlayerPlus.Core.Caching;
using PlayerPlus.Imaging;

namespace PlayerPlus.App;

internal sealed class PhotoLoader
{
    private readonly Dispatcher dispatcher;
    private readonly AutoResetEvent wake = new(false);
    // guards everything below
    private readonly Lock gate = new();
    private readonly SizedCache<Cached> cache;
    private Request? next;
    private Request? full;
    private Ahead? ahead;
    private (int W, int H) box;
    private int generation;
    private volatile int version;

    public PhotoLoader(Dispatcher dispatcher, long budget)
    {
        this.dispatcher = dispatcher;
        cache = new SizedCache<Cached>(budget);
        new Thread(Run) { IsBackground = true, Name = "Photo decode" }.Start();
    }

    // the preview (EXIF thumbnail) and then the frame of the photo asked last
    public event Action<PhotoPicture>? Loaded;

    public event Action<string, MissingCodec?>? Failed;

    public event Action<PhotoPicture>? FullLoaded;

    public long Budget
    {
        set
        {
            int dropped;
            lock (gate)
            {
                cache.Budget = value;
                dropped = cache.Trim(Keep());
            }
            if (dropped > 0) Release();
        }
    }

    // a cached frame comes back at once; otherwise it arrives through Loaded
    public PhotoPicture? Show(string path, IReadOnlyList<string> neighbors, int maxWidth, int maxHeight)
    {
        var stamp = Stamp.Of(path);
        PhotoPicture? hit = null;
        lock (gate)
        {
            if (box != (maxWidth, maxHeight)) cache.Clear();
            box = (maxWidth, maxHeight);
            if (cache.TryGet(path, out var cached))
            {
                if (cached.Stamp == stamp) hit = cached.Picture;
                else cache.Remove(path);
            }
            version++;
            next = hit == null ? new Request(path, version) : null;
            ahead = new Ahead(path, neighbors);
        }
        wake.Set();
        return hit;
    }

    // neighbours known later, once the folder is read
    public void Prefetch(string path, IReadOnlyList<string> neighbors)
    {
        lock (gate)
        {
            if (ahead is { } a && string.Equals(a.Current, path, StringComparison.OrdinalIgnoreCase)
                               && a.Paths.SequenceEqual(neighbors, StringComparer.OrdinalIgnoreCase)) return;
            ahead = new Ahead(path, neighbors);
        }
        wake.Set();
    }

    // every pixel, for a zoom past the screen copy; never cached, the next Show drops it
    public void LoadFull(string path)
    {
        lock (gate) full = new Request(path, version);
        wake.Set();
    }

    // a bigger screen copy for a turned photo, through Loaded
    public void Refine(string path, PhotoOrientation orientation)
    {
        lock (gate)
        {
            // a photo asked meanwhile wins
            if (next != null) return;
            next = new Request(path, version, orientation);
        }
        wake.Set();
    }

    // the first decode pays for JIT and the WIC codec, the background mode pays it ahead
    public void Prewarm()
    {
        lock (gate) next = new Request(null, ++version);
        wake.Set();
    }

    // memory goes back when the window hides or a video plays; true if any frame was held
    public bool Clear()
    {
        lock (gate)
        {
            next = null;
            full = null;
            ahead = null;
            version++;
            generation++;
            var held = cache.Count > 0;
            cache.Clear();
            return held;
        }
    }

    private void Run()
    {
        while (true)
        {
            wake.WaitOne();
            while (true)
            {
                Request? request, big = null;
                Ahead? wanted;
                lock (gate)
                {
                    request = next;
                    next = null;
                    if (request == null)
                    {
                        big = full;
                        full = null;
                    }
                    wanted = ahead;
                }
                // prefetch yields to the UI and render threads drawing the shown photo
                Thread.CurrentThread.Priority = request != null || big != null ? ThreadPriority.Normal : ThreadPriority.BelowNormal;
                if (request != null) DecodeShown(request);
                else if (big != null) DecodeFull(big);
                else if (wanted == null || !PrefetchOne(wanted)) break;
            }
        }
    }

    private void DecodeShown(Request r)
    {
        var clock = Stopwatch.StartNew();
        int gen;
        lock (gate) gen = generation;
        try
        {
            var stamp = r.Path != null ? Stamp.Of(r.Path) : default;
            PhotoSource photo;
            try
            {
                photo = r.Path != null ? PhotoSource.Open(r.Path) : PhotoSource.Open(SampleJpeg());
            }
            catch (Exception e) when (r.Path != null && IsDecodeError(e) && RawPreview.IsRaw(r.Path))
            {
                ShowCameraPreview(r, e.HResult);
                return;
            }
            using var _ = photo;
            if (r.Version != version) return;
            var opened = clock.Elapsed.TotalMilliseconds;

            if (r.Turned == null && r.Version == version && Preview(r.Path, photo) is { } preview) Post(r, preview);
            var previewed = clock.Elapsed.TotalMilliseconds;
            if (r.Version != version) return;

            var (w, h) = Fit(photo, r.Turned ?? photo.Orientation);
            var picture = Frame(r.Path ?? "", photo, w, h);
            if (r.Path == null) return;
            PerfLog.Decoded(r.Path, photo.Width, photo.Height, w, h, opened, previewed, clock.Elapsed.TotalMilliseconds);
            Store(r.Path, picture, stamp, (long)w * 4 * h, gen);
            Post(r, picture);
        }
        catch (Exception e) when (IsDecodeError(e))
        {
            if (r.Path == null || r.Version != version) return;
            var missing = Codecs.Missing(r.Path, e.HResult);
            dispatcher.BeginInvoke(() => Failed?.Invoke(r.Path, missing));
        }
    }

    // a RAW's own JPEG is sharper than its EXIF thumbnail and the RAW decode takes a second
    private PhotoPicture? Preview(string? path, PhotoSource photo)
    {
        if (path != null && RawPreview.IsRaw(path))
        {
            try
            {
                if (RawPreview.Read(path) is { } jpeg)
                {
                    using var embedded = PhotoSource.Open(jpeg.Bytes);
                    var (w, h) = Fit(embedded, photo.Orientation);
                    return Frame(path, embedded, w, h) with { Width = photo.Width, Height = photo.Height, Orientation = photo.Orientation, IsPreview = true };
                }
            }
            catch (Exception e) when (IsDecodeError(e))
            {
            }
        }
        if (photo.Thumbnail() is not { } thumb) return null;
        var small = BitmapSource.Create(thumb.Width, thumb.Height, 96, 96, PixelFormats.Bgr32, null, thumb.Bgr32, thumb.Width * 4);
        small.Freeze();
        return new PhotoPicture(path ?? "", small, photo.Width, photo.Height, photo.Orientation, IsPreview: true);
    }

    // Windows can't decode the RAW, the camera's JPEG stands in for it
    private void ShowCameraPreview(Request r, int error)
    {
        var jpeg = RawPreview.Read(r.Path!) ?? throw new InvalidDataException("No preview inside.");
        using var embedded = PhotoSource.Open(jpeg.Bytes);
        var orientation = jpeg.Orientation ?? embedded.Orientation;
        var (w, h) = Fit(embedded, r.Turned ?? orientation);
        var picture = Frame(r.Path!, embedded, w, h) with { Orientation = orientation, Missing = Codecs.Missing(r.Path!, error) };
        Post(r, picture);
    }

    private void DecodeFull(Request r)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            using var photo = PhotoSource.Open(r.Path!);
            if (r.Version != version) return;
            var picture = Frame(r.Path!, photo, photo.Width, photo.Height);
            PerfLog.FullDecoded(r.Path!, photo.Width, photo.Height, clock.Elapsed.TotalMilliseconds);
            dispatcher.BeginInvoke(() =>
            {
                if (r.Version == version) FullLoaded?.Invoke(picture);
            });
        }
        catch (Exception e) when (IsDecodeError(e))
        {
            // the screen copy stays
        }
    }

    // one neighbour per call, so a newly shown photo never waits for the whole list
    private bool PrefetchOne(Ahead a)
    {
        string? path;
        int gen;
        lock (gate)
        {
            path = a.Paths.FirstOrDefault(p => !cache.Contains(p) && !a.Skipped.Contains(p));
            gen = generation;
            if (path == null)
            {
                if (ahead == a) ahead = null;
                return false;
            }
        }
        a.Skipped.Add(path);
        try
        {
            var stamp = Stamp.Of(path);
            using var photo = PhotoSource.Open(path);
            var (w, h) = Fit(photo, photo.Orientation);
            var size = (long)w * 4 * h;
            lock (gate)
            {
                // the shown photo and the nearer neighbours keep their place in the budget
                if (cache.SizeOf(Keep()) + size > cache.Budget)
                {
                    if (ahead == a) ahead = null;
                    return false;
                }
            }
            var clock = Stopwatch.StartNew();
            Store(path, Frame(path, photo, w, h), stamp, size, gen);
            PerfLog.Prefetched(path, clock.Elapsed.TotalMilliseconds);
        }
        catch (Exception e) when (IsDecodeError(e))
        {
        }
        return true;
    }

    private (int W, int H) Fit(PhotoSource photo, PhotoOrientation orientation)
    {
        (int W, int H) b;
        lock (gate) b = box == default ? (64, 64) : box;
        return PhotoSource.FitSize(photo.Width, photo.Height, orientation, b.W, b.H);
    }

    // decoded into native memory and copied once into the bitmap: a WriteableBitmap would hold two copies
    private static unsafe PhotoPicture Frame(string path, PhotoSource photo, int w, int h)
    {
        var stride = w * 4;
        var size = (long)stride * h;
        if (size > int.MaxValue) throw new OutOfMemoryException();
        var buffer = NativeMemory.Alloc((nuint)size);
        try
        {
            photo.CopyPixels(w, h, (nint)buffer, stride, size);
            var bitmap = BitmapSource.Create(w, h, 96, 96, photo.IsOpaque ? PixelFormats.Bgr32 : PixelFormats.Pbgra32, null, (nint)buffer, (int)size, stride);
            bitmap.Freeze();
            return new PhotoPicture(path, bitmap, photo.Width, photo.Height, photo.Orientation, IsPreview: false, Animated: photo.IsAnimated);
        }
        finally
        {
            NativeMemory.Free(buffer);
        }
    }

    private void Store(string path, PhotoPicture picture, Stamp stamp, long size, int gen)
    {
        int dropped;
        lock (gate)
        {
            if (gen != generation) return;
            cache.Add(path, new Cached(picture, stamp), size);
            dropped = cache.Trim(Keep());
        }
        if (dropped > 0) Release();
    }

    // bitmap memory is native and goes back only when the GC finalizes the bitmaps
    public static void Release() => GC.Collect(2, GCCollectionMode.Forced, blocking: false);

    private List<string> Keep()
    {
        var keep = new List<string>();
        if (ahead != null)
        {
            keep.Add(ahead.Current);
            keep.AddRange(ahead.Paths);
        }
        return keep;
    }

    private void Post(Request r, PhotoPicture picture)
    {
        if (r.Path == null) return;
        dispatcher.BeginInvoke(() =>
        {
            if (r.Version == version) Loaded?.Invoke(picture);
        });
    }

    private static bool IsDecodeError(Exception e) =>
        e is COMException or IOException or UnauthorizedAccessException or InvalidDataException or OutOfMemoryException or ArgumentException;

    // a small JPEG with an EXIF thumbnail, so the prewarm takes every step a camera photo takes
    private static byte[] SampleJpeg()
    {
        var image = BitmapSource.Create(64, 48, 96, 96, PixelFormats.Bgr32, null, new byte[64 * 4 * 48], 64 * 4);
        var thumb = BitmapSource.Create(16, 12, 96, 96, PixelFormats.Bgr32, null, new byte[16 * 4 * 12], 16 * 4);
        var meta = new BitmapMetadata("jpg");
        meta.SetQuery("/app1/ifd/{ushort=274}", (ushort)1);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image, thumb, meta, null));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }

    // a changed file is decoded again
    private readonly record struct Stamp(long Length, DateTime Written)
    {
        public static Stamp Of(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? new Stamp(info.Length, info.LastWriteTimeUtc) : default;
        }
    }

    private sealed record Cached(PhotoPicture Picture, Stamp Stamp);

    private sealed record Request(string? Path, int Version, PhotoOrientation? Turned = null);

    private sealed record Ahead(string Current, IReadOnlyList<string> Paths)
    {
        public HashSet<string> Skipped { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
