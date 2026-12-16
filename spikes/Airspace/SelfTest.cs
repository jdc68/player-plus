using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace PlayerPlus.Spikes.Airspace;

internal static class SelfTest
{
    private const uint GA_ROOT = 2;

    public static async Task RunAsync(MainWindow w, string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new StringBuilder();
        var failed = 0;
        var o = w.Overlay!;

        void Check(string name, bool ok, string detail = "")
        {
            if (!ok) failed++;
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}  {detail}");
        }

        void Info(string line) => log.AppendLine($"INFO  {line}");

        Win32.RECT OverlayRect()
        {
            Win32.GetWindowRect(o.Hwnd, out var r);
            return r;
        }

        bool InSync() => w.ClientScreenRect() == OverlayRect();

        void Shot(string name)
        {
            Win32.GetWindowRect(w.Hwnd, out var r);
            Capture(r, Path.Combine(dir, name + ".png"));
        }

        try
        {
            w.Topmost = true;
            var sw = Stopwatch.StartNew();
            while ((Mpv.GetDouble(w.Ctx, "time-pos") ?? 0) < 0.5 && sw.ElapsedMilliseconds < 10000) await Task.Delay(50);
            Check("playback starts", sw.ElapsedMilliseconds < 10000, $"{sw.ElapsedMilliseconds} ms");
            var drops0 = Mpv.GetLong(w.Ctx, "frame-drop-count") ?? 0;
            var delayed0 = Mpv.GetLong(w.Ctx, "vo-delayed-frame-count") ?? 0;
            Info($"vo={Mpv.GetString(w.Ctx, "current-vo")} hwdec={Mpv.GetString(w.Ctx, "hwdec-current")} gpu-api={Mpv.GetString(w.Ctx, "gpu-api")} display-fps={Mpv.GetDouble(w.Ctx, "display-fps"):F2}");

            await Task.Delay(500);
            Check("initial: overlay covers client", InSync(), $"client {w.ClientScreenRect()} overlay {OverlayRect()}");
            Shot("01-initial");

            Win32.GetWindowRect(w.Hwnd, out var start);
            Win32.SetWindowPos(w.Hwnd, 0, start.Left + 150, start.Top + 80, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER);
            Check("move: in sync right after SetWindowPos", InSync());
            await Task.Delay(300);
            Shot("02-moved");

            var mismatches = 0;
            for (var i = 0; i < 60; i++)
            {
                Win32.GetWindowRect(w.Hwnd, out var r);
                Win32.SetWindowPos(w.Hwnd, 0, r.Left + (i < 30 ? 4 : -4), r.Top + (i < 30 ? 2 : -2), 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOZORDER);
                if (!InSync()) mismatches++;
                await Task.Delay(16);
            }
            Check("drag 60 steps: in sync after every step", mismatches == 0, $"{mismatches} mismatches");

            mismatches = 0;
            var lag = new List<double>();
            for (var i = 0; i < 30; i++)
            {
                Win32.GetWindowRect(w.Hwnd, out var r);
                var dw = i < 15 ? -12 : 12;
                var dh = i < 15 ? -7 : 7;
                var t = Stopwatch.StartNew();
                Win32.SetWindowPos(w.Hwnd, 0, r.Left, r.Top, r.Width + dw, r.Height + dh, Win32.SWP_NOZORDER);
                if (!InSync()) mismatches++;
                var target = w.ClientScreenRect().Width;
                var scale = DpiScale(o);
                while (Math.Abs(o.ActualWidth * scale - target) > 1.5 && t.ElapsedMilliseconds < 300) await Task.Delay(1);
                lag.Add(t.Elapsed.TotalMilliseconds);
                await Task.Delay(16);
            }
            Check("resize 30 steps: window rect in sync", mismatches == 0, $"{mismatches} mismatches");
            Info($"resize: overlay layout catches up in avg {lag.Average():F1} ms, max {lag.Max():F1} ms");
            Shot("03-resized");

            w.WindowState = WindowState.Maximized;
            await Task.Delay(500);
            Check("maximize: overlay covers client", InSync(), $"overlay {OverlayRect()}");
            Shot("04-maximized");
            w.WindowState = WindowState.Normal;
            await Task.Delay(400);
            Check("restore from maximize", InSync());

            w.ToggleFullscreen();
            await Task.Delay(600);
            var mon = Win32.MonitorRect(w.Hwnd);
            Check("fullscreen: overlay covers monitor", OverlayRect() == mon, $"monitor {mon} overlay {OverlayRect()}");
            Shot("05-fullscreen");

            w.WindowState = WindowState.Minimized;
            await Task.Delay(600);
            Check("minimize: overlay hidden", !Win32.IsWindowVisible(o.Hwnd));
            w.WindowState = WindowState.Normal;
            await Task.Delay(600);
            Check("restore: overlay visible and in sync", Win32.IsWindowVisible(o.Hwnd) && InSync(), $"overlay {OverlayRect()}");
            Shot("06-restored-fullscreen");

            w.ToggleFullscreen();
            await Task.Delay(500);
            Check("leave fullscreen: back in sync", InSync(), $"overlay {OverlayRect()}");

            var c = w.ClientScreenRect();
            var center = new Win32.POINT { X = c.Left + c.Width / 2, Y = c.Top + c.Height / 2 };
            Check("hit test: video area belongs to overlay", Win32.GetAncestor(Win32.WindowFromPoint(center), GA_ROOT) == o.Hwnd);
            var bp = o.PlayButtonScreenCenter();
            var button = new Win32.POINT { X = (int)bp.X, Y = (int)bp.Y };
            var onButton = Win32.GetAncestor(Win32.WindowFromPoint(button), GA_ROOT) == o.Hwnd;
            Check("hit test: play button belongs to overlay", onButton);
            if (onButton)
            {
                Win32.GetCursorPos(out var saved);
                var before = Mpv.GetFlag(w.Ctx, "pause") ?? false;
                Click(button);
                await Task.Delay(400);
                var after = Mpv.GetFlag(w.Ctx, "pause") ?? false;
                Check("click on play button toggles pause", before != after, $"{before} -> {after}");
                Click(button);
                await Task.Delay(300);
                Win32.SetCursorPos(saved.X, saved.Y);
            }

            w.Seek(30, exact: true);
            await Task.Delay(800);
            var pos = Mpv.GetDouble(w.Ctx, "time-pos") ?? -1;
            Check("seek to 0:30", pos is >= 29.5 and < 32, $"time-pos {pos:F2}");

            o.AutoHide = false;
            o.SetChromeVisible(true);
            var cpuShown = await MeasureCpu(5000);
            o.SetChromeVisible(false);
            var cpuHidden = await MeasureCpu(5000);
            o.SetChromeVisible(true);
            Info($"CPU of the whole process (mpv decode included), % of one core: controls shown {cpuShown:F1}, hidden {cpuHidden:F1}");

            var drops = (Mpv.GetLong(w.Ctx, "frame-drop-count") ?? 0) - drops0;
            var delayed = (Mpv.GetLong(w.Ctx, "vo-delayed-frame-count") ?? 0) - delayed0;
            Info($"during the test: dropped frames {drops}, delayed frames {delayed}, overlay syncs {w.SyncCount}");
        }
        catch (Exception ex)
        {
            failed++;
            log.AppendLine($"FAIL  exception  {ex}");
        }

        log.AppendLine(failed == 0 ? "RESULT  all checks passed" : $"RESULT  {failed} failed");
        await File.WriteAllTextAsync(Path.Combine(dir, "selftest.txt"), log.ToString());
        Application.Current.Shutdown(failed == 0 ? 0 : 1);
    }

    private static double DpiScale(Window o) =>
        PresentationSource.FromVisual(o)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

    private static void Click(Win32.POINT p)
    {
        Win32.SetCursorPos(p.X, p.Y);
        Win32.mouse_event(Win32.MOUSEEVENTF_LEFTDOWN, 0, 0, 0, 0);
        Win32.mouse_event(Win32.MOUSEEVENTF_LEFTUP, 0, 0, 0, 0);
    }

    private static async Task<double> MeasureCpu(int ms)
    {
        var p = Process.GetCurrentProcess();
        var cpu0 = p.TotalProcessorTime;
        var t = Stopwatch.StartNew();
        await Task.Delay(ms);
        p.Refresh();
        return (p.TotalProcessorTime - cpu0).TotalMilliseconds / t.Elapsed.TotalMilliseconds * 100;
    }

    private static void Capture(Win32.RECT r, string path)
    {
        var screen = Win32.GetDC(0);
        var mem = Win32.CreateCompatibleDC(screen);
        var bmp = Win32.CreateCompatibleBitmap(screen, r.Width, r.Height);
        var old = Win32.SelectObject(mem, bmp);
        try
        {
            Win32.BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.Left, r.Top, 0x00CC0020 | 0x40000000);
            Win32.SelectObject(mem, old);
            var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using var fs = File.Create(path);
            enc.Save(fs);
        }
        finally
        {
            Win32.DeleteObject(bmp);
            Win32.DeleteDC(mem);
            Win32.ReleaseDC(0, screen);
        }
    }
}
