using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PlayerPlus.Interop;

namespace PlayerPlus.App.Panels;

internal static class ThumbnailLoader
{
    // two STA threads, the newest request goes first
    private const int CacheSize = 600;

    private static readonly Lock Gate = new();
    private static readonly List<Request> Queue = [];
    private static readonly Dictionary<string, LinkedListNode<(string Key, ImageSource Image)>> Cache = [];
    private static readonly LinkedList<(string Key, ImageSource Image)> Recent = new();
    private static readonly SemaphoreSlim Pending = new(0);
    private static int threads;

    internal sealed class Request(string path, int size, Dispatcher dispatcher, Action<ImageSource> done)
    {
        public string Path { get; } = path;
        public int Size { get; } = size;
        public string Key { get; } = $"{size}|{path}";
        public Dispatcher Dispatcher { get; } = dispatcher;
        public Action<ImageSource> Done { get; } = done;
        public volatile bool Cancelled;
    }

    public static ImageSource? Cached(string path, int size)
    {
        lock (Gate)
        {
            if (!Cache.TryGetValue($"{size}|{path}", out var node)) return null;
            Recent.Remove(node);
            Recent.AddFirst(node);
            return node.Value.Image;
        }
    }

    // a shown thumbnail asks again
    public static event Action<string>? Changed;

    // the file changed on disk, the shell makes its thumbnail again
    public static void Forget(string path)
    {
        lock (Gate)
        {
            foreach (var key in Cache.Keys.Where(k => k[(k.IndexOf('|') + 1)..].Equals(path, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                Recent.Remove(Cache[key]);
                Cache.Remove(key);
            }
        }
        Changed?.Invoke(path);
    }

    public static Request Load(string path, int size, Action<ImageSource> done)
    {
        var request = new Request(path, size, Dispatcher.CurrentDispatcher, done);
        lock (Gate)
        {
            Queue.Add(request);
            if (threads < 2)
            {
                threads++;
                var thread = new Thread(Work) { IsBackground = true, Name = "Thumbnails", Priority = ThreadPriority.BelowNormal };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
        }
        Pending.Release();
        return request;
    }

    private static void Work()
    {
        while (true)
        {
            Pending.Wait();
            Request? request;
            lock (Gate)
            {
                if (Queue.Count == 0) continue;
                request = Queue[^1];
                Queue.RemoveAt(Queue.Count - 1);
            }
            if (request.Cancelled) continue;

            var image = Cached(request.Path, request.Size) ?? Decode(request);
            if (image == null) continue;
            request.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (!request.Cancelled) request.Done(image);
            });
        }
    }

    private static ImageSource? Decode(Request request)
    {
        ThumbnailPixels? pixels;
        try
        {
            pixels = ShellThumbnails.Get(request.Path, request.Size);
        }
        catch (Exception)
        {
            // a broken thumbnail handler must not take the app down
            return null;
        }
        if (pixels == null) return null;

        var format = pixels.HasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32;
        var image = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, format, null, pixels.Bgra, pixels.Width * 4);
        image.Freeze();
        lock (Gate)
        {
            if (!Cache.ContainsKey(request.Key))
            {
                Cache[request.Key] = Recent.AddFirst((request.Key, image));
                if (Recent.Count > CacheSize)
                {
                    Cache.Remove(Recent.Last!.Value.Key);
                    Recent.RemoveLast();
                }
            }
        }
        return image;
    }
}
