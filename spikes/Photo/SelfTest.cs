using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayerPlus.Spikes.Photo;

internal static class SelfTest
{
    public static async Task RunAsync(ViewerWindow w, List<string> files, string dir)
    {
        Directory.CreateDirectory(dir);
        w.Topmost = true;
        var log = new StringBuilder();
        void Line(string s) => log.AppendLine(s);

        try
        {
            Line($"render tier {RenderCapability.Tier >> 16}, max hardware texture {RenderCapability.MaxHardwareTextureSize.Width}x{RenderCapability.MaxHardwareTextureSize.Height}, dpi scale {w.DpiScale:F2}, window {w.ScreenWidthPx}px wide");
            Line($"process private bytes at start {MB(PrivateBytes())}");
            Line("");

            foreach (var path in files)
            {
                var info = Decoders.ReadInfo(path);
                Line($"== {Path.GetFileName(path)}  {info.Width}x{info.Height} ({info.Width * (long)info.Height / 1e6:F0} MP), {MB(new FileInfo(path).Length)} on disk");

                var meta = await Task.Run(() => Time(6, () => Decoders.ReadInfo(path)));
                Line($"read size + EXIF:       first {meta[0]:F1} ms, median of rest {Median(meta.Skip(1)):F1} ms");

                var target = Math.Min(info.Width, w.ScreenWidthPx);
                var screen = await Task.Run(() => Time(6, () => Decoders.Decode(path, target)));
                Line($"decode to {target}px wide: first {screen[0]:F1} ms, median of rest {Median(screen.Skip(1)):F1} ms");

                var factor = 1;
                BitmapSource? scaled = null;
                var wic = await Task.Run(() => Time(6, () => scaled = Wic.DecodeScaled(path, info.Width, info.Height, target, out factor)));
                Line($"WIC DCT-scaled decode:  first {wic[0]:F1} ms, median of rest {Median(wic.Skip(1)):F1} ms (1/{factor} -> {scaled!.PixelWidth}x{scaled.PixelHeight}, {scaled.Format})");

                Collect();
                var before = PrivateBytes();
                BitmapSource? full = null;
                var fullTimes = await Task.Run(() => Time(3, () => full = Decoders.Decode(path, null)));
                Collect();
                var held = PrivateBytes() - before;
                Line($"decode full size:       first {fullTimes[0]:F0} ms, median of rest {Median(fullTimes.Skip(1)):F0} ms, holds {MB(held)} ({full!.Format}, {MB((long)full.PixelWidth * full.PixelHeight * full.Format.BitsPerPixel / 8)} raw)");
                full = null;
                Collect();

                var sw = Stopwatch.StartNew();
                w.Open(files.IndexOf(path));
                await NextFrame();
                await NextFrame();
                Line($"open to first frame (screen-size decode + render): {sw.ElapsedMilliseconds} ms");
                await Task.Delay(400);

                w.StartRecording();
                sw.Restart();
                w.EnsureFullRes();
                if (w.FullResTask is { } task) await task;
                var swapAt = sw.ElapsedMilliseconds;
                await Task.Delay(1000);
                var swap = w.StopRecording();
                Line($"full-res swap (decode on background thread {swapAt} ms): frames while decoding and 1 s after: {Stats(swap)}");
                Line($"private bytes with full-res shown {MB(PrivateBytes())}");

                w.StartRecording();
                var anchor = new Point(w.Image.ActualWidth * 0.62, w.Image.ActualHeight * 0.41);
                w.ZoomAt(anchor, w.FitToActual() * 10);
                sw.Restart();
                while (!w.Settled && sw.ElapsedMilliseconds < 4000) await Task.Delay(5);
                var zoomMs = sw.ElapsedMilliseconds;
                var zoomIn = w.StopRecording();
                Line($"animated zoom fit -> 1000% ({zoomMs} ms): {Stats(zoomIn)}");
                await NextFrame();
                Shot(w, Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + "-1000.png"));

                w.StartRecording();
                w.PanVelocity = new Vector(-700, -400);
                await Task.Delay(2000);
                w.PanVelocity = default;
                var pan = w.StopRecording();
                Line($"pan at 1000%, 2 s:                {Stats(pan)}");

                w.ZoomAt(anchor, w.FitToActual() * 2);
                while (!w.Settled) await Task.Delay(5);
                w.StartRecording();
                w.PanVelocity = new Vector(900, 500);
                await Task.Delay(2000);
                w.PanVelocity = default;
                var pan2 = w.StopRecording();
                Line($"pan at 200%, 2 s:                 {Stats(pan2)}");

                w.StartRecording();
                w.ResetZoom();
                sw.Restart();
                while (!w.Settled && sw.ElapsedMilliseconds < 4000) await Task.Delay(5);
                var zoomOut = w.StopRecording();
                Line($"animated zoom back to fit:        {Stats(zoomOut)}");
                Shot(w, Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + "-fit.png"));
                Line("");
            }
        }
        catch (Exception ex)
        {
            Line($"FAIL {ex}");
        }

        await File.WriteAllTextAsync(Path.Combine(dir, "photo-selftest.txt"), log.ToString());
        Application.Current.Shutdown();
    }

    private static List<double> Time(int n, Action a)
    {
        var r = new List<double>();
        for (var i = 0; i < n; i++)
        {
            var sw = Stopwatch.StartNew();
            a();
            r.Add(sw.Elapsed.TotalMilliseconds);
        }
        return r;
    }

    private static double Median(IEnumerable<double> xs)
    {
        var a = xs.OrderBy(x => x).ToArray();
        return a.Length == 0 ? 0 : a[a.Length / 2];
    }

    private static string Stats(List<double> xs)
    {
        if (xs.Count == 0) return "no frames";
        var a = xs.OrderBy(x => x).ToArray();
        var med = a[a.Length / 2];
        var p95 = a[(int)(a.Length * 0.95)];
        var hitches = xs.Count(x => x > med * 2);
        return $"{xs.Count} frames, {1000 / xs.Average():F0} fps, median {med:F1} ms, p95 {p95:F1} ms, max {a[^1]:F1} ms, hitches {hitches}";
    }

    private static Task NextFrame()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler? h = null;
        h = (_, _) => { CompositionTarget.Rendering -= h; tcs.TrySetResult(); };
        CompositionTarget.Rendering += h;
        return tcs.Task;
    }

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    private static long PrivateBytes()
    {
        using var p = Process.GetCurrentProcess();
        return p.PrivateMemorySize64;
    }

    private static string MB(long bytes) => $"{bytes / 1024.0 / 1024.0:F0} MB";

    // real screen pixels, so the GPU path is what gets checked
    private static void Shot(Window w, string path)
    {
        var src = (FrameworkElement)w.Content;
        var dpi = VisualTreeHelper.GetDpi(w);
        var origin = src.PointToScreen(new Point(0, 0));
        int x = (int)origin.X, y = (int)origin.Y, cw = (int)(src.ActualWidth * dpi.DpiScaleX), ch = (int)(src.ActualHeight * dpi.DpiScaleY);
        var screen = Gdi.GetDC(0);
        var mem = Gdi.CreateCompatibleDC(screen);
        var bmp = Gdi.CreateCompatibleBitmap(screen, cw, ch);
        var old = Gdi.SelectObject(mem, bmp);
        try
        {
            Gdi.BitBlt(mem, 0, 0, cw, ch, screen, x, y, 0x00CC0020 | 0x40000000);
            Gdi.SelectObject(mem, old);
            var img = Imaging.CreateBitmapSourceFromHBitmap(bmp, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(img));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
        finally
        {
            Gdi.DeleteObject(bmp);
            Gdi.DeleteDC(mem);
            Gdi.ReleaseDC(0, screen);
        }
    }
}

internal static partial class Gdi
{
    [System.Runtime.InteropServices.LibraryImport("user32.dll")] public static partial nint GetDC(nint hwnd);
    [System.Runtime.InteropServices.LibraryImport("user32.dll")] public static partial int ReleaseDC(nint hwnd, nint dc);
    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleDC(nint dc);
    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")] public static partial nint CreateCompatibleBitmap(nint dc, int w, int h);
    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")] public static partial nint SelectObject(nint dc, nint obj);
    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")] public static partial int BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")] public static partial int DeleteObject(nint obj);
    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")] public static partial int DeleteDC(nint dc);
}
