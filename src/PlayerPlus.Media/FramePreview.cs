using System.Globalization;

namespace PlayerPlus.Media;

public sealed class FramePreview : IDisposable
{
    private static readonly TimeSpan FrameWait = TimeSpan.FromSeconds(5);

    private readonly int width;
    private readonly SynchronizationContext? context;
    private readonly Action<string, MpvImage> onFrame;
    private readonly Lock gate = new();
    private readonly AutoResetEvent wake = new(false);
    private readonly AutoResetEvent settled = new(false);
    private readonly ManualResetEventSlim free = new(true);
    private readonly Thread worker;
    private (string Path, double Time)? wanted;
    private bool stopping;
    private bool disposed;
    private volatile bool failed;

    // the frame comes with its path, turned the way the file asks
    public FramePreview(SynchronizationContext? context, Action<string, MpvImage> onFrame, int width = 320)
    {
        this.width = width;
        this.context = context;
        this.onFrame = onFrame;
        worker = new Thread(Run) { IsBackground = true, Name = "frame preview" };
        worker.Start();
    }

    // only the latest request counts
    public void Show(string path, double time)
    {
        lock (gate)
        {
            if (disposed) return;
            wanted = (path, time);
            free.Reset();
        }
        wake.Set();
    }

    // with a timeout it waits until the file is free
    public void Stop(TimeSpan? wait = null)
    {
        lock (gate)
        {
            wanted = null;
            if (disposed || free.IsSet) return;
            stopping = true;
        }
        settled.Set();
        wake.Set();
        if (wait is { } timeout) free.Wait(timeout);
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            wanted = null;
        }
        settled.Set();
        wake.Set();
        worker.Join();
    }

    private void Run()
    {
        MpvPlayer? player = null;
        string? loaded = null;
        try
        {
            while (true)
            {
                wake.WaitOne();
                (string Path, double Time)? request;
                bool stop;
                lock (gate)
                {
                    if (disposed) return;
                    (request, wanted) = (wanted, null);
                    (stop, stopping) = (stopping, false);
                }
                try
                {
                    if (stop)
                    {
                        player?.StopAndWait(FrameWait);
                        loaded = null;
                    }
                    if (request is { } r)
                    {
                        player ??= Create();
                        Take(player, r.Path, r.Time, r.Path != loaded);
                        loaded = r.Path;
                    }
                }
                catch (MpvException)
                {
                }
                lock (gate)
                {
                    if (loaded == null && wanted == null && !stopping) free.Set();
                }
            }
        }
        finally
        {
            player?.Dispose();
            free.Set();
        }
    }

    private void Take(MpvPlayer player, string path, double time, bool load)
    {
        if (!load && failed) return;
        var at = time.ToString(CultureInfo.InvariantCulture);
        settled.Reset();
        if (load)
        {
            failed = false;
            player.Set("start", at);
            player.Load(path);
        }
        else
        {
            player.Command("seek", at, "absolute+keyframes");
        }
        if (!settled.WaitOne(FrameWait) || failed) return;
        lock (gate)
        {
            if (stopping || disposed) return;
        }
        if (player.Frame() is not { } frame) return;
        if (context == null) onFrame(path, frame);
        else context.Post(_ => onFrame(path, frame), null);
    }

    private MpvPlayer Create()
    {
        var player = new MpvPlayer(
        [
            new("vo", "null"), new("aid", "no"), new("sid", "no"), new("audio-file-auto", "no"), new("sub-auto", "no"),
            new("idle", "yes"), new("pause", "yes"), new("keep-open", "yes"), new("hr-seek", "no"),
            new("hwdec", "no"), new("vd-lavc-threads", "2"), new("vd-lavc-skiploopfilter", "all"),
            new("vf", $"lavfi=[scale=w={width}:h=-2:flags=fast_bilinear]"),
            // one frame at a time: nothing is read ahead
            new("cache", "no"), new("demuxer-readahead-secs", "0"), new("demuxer-max-bytes", "8MiB"),
            new("config", "no"), new("terminal", "no"), new("osc", "no"), new("load-scripts", "no"), new("ytdl", "no"),
            new("input-default-bindings", "no"),
        ]);
        player.PlaybackRestarted += () => settled.Set();
        player.FileEnded += e =>
        {
            if (e.Reason != MpvEndReason.Error) return;
            failed = true;
            settled.Set();
        };
        return player;
    }
}
