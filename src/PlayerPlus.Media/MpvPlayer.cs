using System.Runtime.InteropServices;
using static PlayerPlus.Media.MpvNative;

namespace PlayerPlus.Media;

public sealed unsafe class MpvPlayer : IDisposable
{
    private readonly nint ctx;
    private readonly SynchronizationContext? context;
    private readonly Thread events;
    private readonly Lock gate = new();
    private readonly List<string> observed = [];
    private volatile bool closing;
    private volatile bool disposed;
    private ManualResetEventSlim? idle;

    // events come on the given context, or on the event thread without one
    public MpvPlayer(IEnumerable<KeyValuePair<string, string>> options, SynchronizationContext? context = null, string? logLevel = null)
    {
        if (!MpvLibrary.TryLoad(out var failure)) throw new MpvException(failure ?? "libmpv didn't load");
        ctx = mpv_create();
        if (ctx == 0) throw new MpvException("mpv_create failed");
        try
        {
            foreach (var (name, value) in options) Check(mpv_set_option_string(ctx, name, value), $"option {name}={value}");
            Check(mpv_initialize(ctx), "mpv_initialize");
            if (logLevel != null) Check(mpv_request_log_messages(ctx, logLevel), "log level");
        }
        catch
        {
            mpv_terminate_destroy(ctx);
            throw;
        }
        this.context = context;
        Observe("idle-active", MpvFormat.Flag);
        events = new Thread(Loop) { IsBackground = true, Name = "mpv events" };
        events.Start();
    }

    public static Version ApiVersion
    {
        get
        {
            if (!MpvLibrary.TryLoad(out var failure)) throw new MpvException(failure ?? "libmpv didn't load");
            var v = mpv_client_api_version();
            return new Version((int)(v >> 16), (int)(v & 0xFFFF));
        }
    }

    public event Action<string, object?>? PropertyChanged;
    public event Action? FileStarted;
    public event Action? FileLoaded;
    public event Action<MpvEndFile>? FileEnded;
    public event Action? VideoReconfigured;
    public event Action? PlaybackRestarted;
    public event Action<MpvLogMessage>? Logged;

    public void Load(string path) => Command("loadfile", path, "replace");

    public void Command(params string[] args)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var ptrs = stackalloc nint[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++) ptrs[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            ptrs[args.Length] = 0;
            Check(mpv_command(ctx, ptrs), args.Length > 0 ? args[0] : "command");
        }
        finally
        {
            for (var i = 0; i < args.Length; i++) Marshal.FreeCoTaskMem(ptrs[i]);
        }
    }

    // the current frame after filters, without subtitles
    public MpvImage? Frame()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        fixed (byte* name = "screenshot-raw\0"u8, what = "video\0"u8)
        {
            var args = stackalloc nint[] { (nint)name, (nint)what, 0 };
            Node result;
            if (mpv_command_ret(ctx, args, &result) < 0) return null;
            try
            {
                if (result.Format != FormatNodeMap) return null;
                var map = (NodeList*)result.Data;
                long width = 0, height = 0, stride = 0;
                byte[]? pixels = null;
                for (var i = 0; i < map->Count; i++)
                {
                    var value = map->Values[i];
                    switch (Utf8(map->Keys[i]))
                    {
                        case "w": width = value.Int; break;
                        case "h": height = value.Int; break;
                        case "stride": stride = value.Int; break;
                        case "data" when value.Format == FormatByteArray:
                            var bytes = (ByteArray*)value.Data;
                            pixels = new ReadOnlySpan<byte>(bytes->Data, checked((int)bytes->Size)).ToArray();
                            break;
                    }
                }
                return pixels == null || width <= 0 || height <= 0 ? null : new MpvImage((int)width, (int)height, (int)stride, pixels);
            }
            finally
            {
                mpv_free_node_contents(&result);
            }
        }
    }

    // stops playback and waits until mpv has let go of the file
    public bool StopAndWait(TimeSpan timeout)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (GetFlag("idle-active") == true) return true;
        using var waiter = new ManualResetEventSlim();
        idle = waiter;
        try
        {
            Command("stop");
            return waiter.Wait(timeout);
        }
        finally
        {
            idle = null;
        }
    }

    public void Observe(string name, MpvFormat format)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ulong id;
        lock (gate)
        {
            observed.Add(name);
            id = (ulong)observed.Count;
        }
        Check(mpv_observe_property(ctx, id, name, format), $"observe {name}");
    }

    public void Set(string name, string value) => Check(mpv_set_property_string(Live, name, value), $"set {name}");

    public void Set(string name, bool value)
    {
        var flag = value ? 1 : 0;
        Check(mpv_set_property(Live, name, MpvFormat.Flag, &flag), $"set {name}");
    }

    public void Set(string name, long value) => Check(mpv_set_property(Live, name, MpvFormat.Int64, &value), $"set {name}");

    public void Set(string name, double value) => Check(mpv_set_property(Live, name, MpvFormat.Double, &value), $"set {name}");

    public string? GetString(string name)
    {
        var p = mpv_get_property_string(Live, name);
        if (p == 0) return null;
        try
        {
            return Marshal.PtrToStringUTF8(p);
        }
        finally
        {
            mpv_free(p);
        }
    }

    public bool? GetFlag(string name)
    {
        int v;
        return mpv_get_property(Live, name, MpvFormat.Flag, &v) >= 0 ? v != 0 : null;
    }

    public long? GetLong(string name)
    {
        long v;
        return mpv_get_property(Live, name, MpvFormat.Int64, &v) >= 0 ? v : null;
    }

    public double? GetDouble(string name)
    {
        double v;
        return mpv_get_property(Live, name, MpvFormat.Double, &v) >= 0 ? v : null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        closing = true;
        mpv_wakeup(ctx);
        events.Join();
        mpv_terminate_destroy(ctx);
    }

    private nint Live
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return ctx;
        }
    }

    private void Loop()
    {
        while (!closing)
        {
            var e = mpv_wait_event(ctx, -1);
            switch (e->Id)
            {
                case EventShutdown:
                    return;
                case EventPropertyChange:
                    OnProperty(e->ReplyUserdata, (PropertyData*)e->Data);
                    break;
                case EventStartFile:
                    Raise(() => FileStarted?.Invoke());
                    break;
                case EventFileLoaded:
                    Raise(() => FileLoaded?.Invoke());
                    break;
                case EventEndFile:
                    var end = (EndFileData*)e->Data;
                    var info = new MpvEndFile((MpvEndReason)end->Reason, end->Error, end->Error < 0 ? ErrorText(end->Error) : null);
                    Raise(() => FileEnded?.Invoke(info));
                    break;
                case EventVideoReconfig:
                    Raise(() => VideoReconfigured?.Invoke());
                    break;
                case EventPlaybackRestart:
                    Raise(() => PlaybackRestarted?.Invoke());
                    break;
                case EventLogMessage:
                    var log = (LogData*)e->Data;
                    var message = new MpvLogMessage(Utf8(log->Prefix), Utf8(log->Level), Utf8(log->Text).TrimEnd('\n'));
                    Raise(() => Logged?.Invoke(message));
                    break;
            }
        }
    }

    private void OnProperty(ulong id, PropertyData* p)
    {
        string name;
        lock (gate)
        {
            if (id == 0 || id > (ulong)observed.Count) return;
            name = observed[(int)id - 1];
        }
        object? value = p->Format switch
        {
            MpvFormat.Flag => *(int*)p->Data != 0,
            MpvFormat.Int64 => *(long*)p->Data,
            MpvFormat.Double => *(double*)p->Data,
            MpvFormat.String => Marshal.PtrToStringUTF8(*(nint*)p->Data),
            _ => null,
        };
        if (name == "idle-active" && value is true) idle?.Set();
        Raise(() => PropertyChanged?.Invoke(name, value));
    }

    private void Raise(Action action)
    {
        if (context == null)
        {
            action();
            return;
        }
        context.Post(static s => ((Action)s!)(), (Action)(() =>
        {
            if (!disposed) action();
        }));
    }

    private static string Utf8(byte* s) => Marshal.PtrToStringUTF8((nint)s) ?? "";

    private static void Check(int rc, string what)
    {
        if (rc < 0) throw new MpvException($"mpv {what} failed: {ErrorText(rc)}", rc);
    }
}
