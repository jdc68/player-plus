using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayerPlus.Spikes.Startup;

internal static partial class App
{
    public static int Run(Options opts, long mainAt)
    {
        var exp = Environment.GetEnvironmentVariable("PLAYERPLUS_EXP") ?? "";
        if (exp.Contains("preload")) new Thread(Preload) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        if (exp.Contains("sw")) RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var viewer = new Viewer(opts, mainAt);
        app.Startup += (_, _) => viewer.Start();
        return app.Run();
    }

    private static void Preload()
    {
        foreach (var name in new[] { "PresentationFramework.Aero2", "PresentationFramework", "PresentationCore", "WindowsBase", "System.Xaml", "UIAutomationTypes", "UIAutomationProvider" })
            System.Reflection.Assembly.Load(name);
        foreach (var t in new[] { typeof(FrameworkElement), typeof(Control), typeof(Window), typeof(Image), typeof(Panel), typeof(TextBlock), typeof(Border), typeof(ContentPresenter), typeof(System.Windows.Documents.AdornerDecorator), typeof(System.Windows.Documents.AdornerLayer) })
            System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(t.TypeHandle);
    }

    [LibraryImport("user32.dll")] public static partial int GetSystemMetrics(int index);
}

internal sealed class Viewer(Options opts, long mainAt)
{
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private Window? window;
    private int opened;

    public void Start()
    {
        StartPipeServer();
        if (opts.Background)
        {
            var t = Program.Now();
            Warm();
            Log($"ready\tmain_ms={Program.Ms(Program.CreationTime(), mainAt):F1}\twarm_ms={Program.Ms(t, Program.Now()):F1}");
            return;
        }
        if (opts.File != null) _ = OpenAsync(opts.File, Program.CreationTime(), "cold");
    }

    private void Warm()
    {
        EnsureWindow();
        new WindowInteropHelper(window!).EnsureHandle();
        var enc = new JpegBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(16, 16, 96, 96, PixelFormats.Bgr32, null, new byte[16 * 16 * 4], 64)));
        using var ms = new MemoryStream();
        enc.Save(ms);
        var tmp = Path.Combine(Path.GetTempPath(), "playerplus-warm.jpg");
        File.WriteAllBytes(tmp, ms.ToArray());
        DecodeScaled(tmp, 8);
    }

    private void EnsureWindow()
    {
        if (window != null) return;
        window = new Window
        {
            Title = "Player+ startup spike",
            Width = 1280,
            Height = 800,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x0D, 0x0D)),
            Content = image,
            ShowActivated = true,
        };
    }

    private async Task OpenAsync(string path, long requestedAt, string kind)
    {
        var handledAt = Program.Now();
        var n = ++opened;
        EnsureWindow();
        var width = Math.Max(800, App.GetSystemMetrics(0));
        var decode = Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            BitmapSource bmp;
            if (opts.WpfDecode)
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                bmp = Decode(fs, width);
            }
            else
            {
                bmp = DecodeScaled(path, width);
            }
            return (bmp, sw.Elapsed.TotalMilliseconds);
        });
        var probe = Stopwatch.StartNew();
        new WindowInteropHelper(window!).EnsureHandle();
        var handleMs = probe.Elapsed.TotalMilliseconds;
        window!.Show();
        var showOnlyMs = probe.Elapsed.TotalMilliseconds - handleMs;
        window.Activate();
        var shownAt = Program.Now();
        await NextFrame();
        var windowAt = Program.Now();
        var (bmp, decodeMs) = await decode;
        image.Source = bmp;
        await NextFrame();
        await NextFrame();
        var photoAt = Program.Now();

        using var p = Process.GetCurrentProcess();
        var line = $"{kind}\tn={n}\ttotal_ms={Program.Ms(requestedAt, photoAt):F1}\tto_handler_ms={Program.Ms(requestedAt, handledAt):F1}\tshow_ms={Program.Ms(requestedAt, shownAt):F1}\twindow_ms={Program.Ms(requestedAt, windowAt):F1}\thandle_ms={handleMs:F1}\tshowonly_ms={showOnlyMs:F1}\tdecode_ms={decodeMs:F1}\tprivate_mb={p.PrivateMemorySize64 / 1048576}\tws_mb={p.WorkingSet64 / 1048576}";
        if (kind == "cold") line += $"\tclr_to_main_ms={Program.Ms(requestedAt, mainAt):F1}";
        Log(line);

        if (opts.Exit)
        {
            Application.Current.Shutdown();
        }
        else if (opts.Background)
        {
            await Task.Delay(300);
            window.Hide();
            image.Source = null;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            LogMemory("released");
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            LogMemory("aggressive");
        }
    }

    private void LogMemory(string label)
    {
        using var p = Process.GetCurrentProcess();
        var gc = GC.GetGCMemoryInfo();
        Log($"{label}\tprivate_mb={p.PrivateMemorySize64 / 1048576}\tws_mb={p.WorkingSet64 / 1048576}\tgc_heap_mb={gc.HeapSizeBytes / 1048576}\tgc_committed_mb={gc.TotalCommittedBytes / 1048576}");
    }

    private static BitmapSource DecodeScaled(string path, int width)
    {
        int w, h;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess))
        {
            var frame = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            (w, h) = (frame.PixelWidth, frame.PixelHeight);
        }
        var bmp = Photo.Wic.DecodeScaled(path, w, h, Math.Min(w, width), out _);
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource Decode(Stream s, int width)
    {
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.StreamSource = s;
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bi.DecodePixelWidth = width;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    private void StartPipeServer()
    {
        var dispatcher = Application.Current.Dispatcher;
        new Thread(() =>
        {
            while (true)
            {
                using var server = new NamedPipeServerStream(Program.PipeName, PipeDirection.In, 1);
                server.WaitForConnection();
                using var reader = new StreamReader(server);
                var parts = (reader.ReadLine() ?? "").Split('\t');
                if (parts.Length < 3) continue;
                var at = long.Parse(parts[0]);
                if (parts[1] == "quit")
                {
                    dispatcher.BeginInvoke(() => Application.Current.Shutdown());
                    return;
                }
                dispatcher.BeginInvoke(() => _ = OpenAsync(parts[2], at, "warm"));
            }
        }) { IsBackground = true, Name = "pipe" }.Start();
    }

    private void Log(string line)
    {
        if (opts.Log != null) File.AppendAllText(opts.Log, line + "\n");
    }

    private static Task NextFrame()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler? h = null;
        h = (_, _) => { CompositionTarget.Rendering -= h; tcs.TrySetResult(); };
        CompositionTarget.Rendering += h;
        return tcs.Task;
    }
}
