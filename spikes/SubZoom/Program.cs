using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPlus.Spikes.Airspace;

namespace PlayerPlus.Spikes.SubZoom;

internal static partial class Program
{
    private const int EventFileLoaded = 8;
    private const int EventPlaybackRestart = 21;

    private static readonly (string Name, (string, string)[] Props)[] Configs =
    [
        ("default", []),
        ("use-margins=no", [("sub-use-margins", "no")]),
        ("ass-force-margins", [("sub-ass-force-margins", "yes")]),
        ("ass-override=force", [("sub-ass-override", "force")]),
    ];

    private static readonly (string Name, double Zoom, double PanX, double PanY, double Panscan)[] States =
    [
        ("fit", 0, 0, 0, 0),
        ("fill", 0, 0, 0, 1),
        ("zoom2", 1, 0, 0, 0),
        ("zoom2 pan down", 1, 0, 0.4, 0),
        ("zoom2 pan up", 1, 0, -0.4, 0),
        ("zoom4 corner", 2, 0.4, -0.4, 0),
    ];

    private static nint ctx;
    private static StreamWriter report = null!;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: SubZoomSpike <out dir> <video>");
            return 2;
        }
        var dir = Directory.CreateDirectory(args[0]).FullName;
        var video = Path.GetFullPath(args[1]);
        var subs = WriteSubtitles(dir);
        Directory.CreateDirectory(Path.Combine(dir, "shots"));
        using (report = new StreamWriter(Path.Combine(dir, "subzoom.txt"), false, new UTF8Encoding(false)))
        {
            Run(dir, video, subs);
        }
        Console.WriteLine(File.ReadAllText(Path.Combine(dir, "subzoom.txt")));
        return 0;
    }

    private static void Run(string dir, string video, string[] subs)
    {
        ctx = Mpv.mpv_create();
        foreach (var (k, v) in new[]
        {
            ("vo", "gpu-next"), ("gpu-api", "d3d11"), ("hwdec", "auto-safe"), ("force-window", "yes"),
            ("geometry", "1280x960+40+40"), ("keep-open", "yes"), ("pause", "yes"), ("osd-level", "0"),
            ("input-default-bindings", "no"), ("input-vo-keyboard", "no"), ("sub-auto", "no"),
            ("screenshot-format", "png"), ("screenshot-png-compression", "1"), ("border", "no"),
        }) Mpv.Set(ctx, k, v);
        Check(Mpv.mpv_initialize(ctx), "initialize");

        Mpv.Command(ctx, "loadfile", video);
        WaitFor(EventFileLoaded, 10000);
        WaitFor(EventPlaybackRestart, 10000);
        Mpv.Command(ctx, "seek", "5", "absolute+exact");
        WaitFor(EventPlaybackRestart, 10000);

        Line($"mpv {Mpv.GetString(ctx, "mpv-version")}, window {Mpv.GetLong(ctx, "osd-width")}x{Mpv.GetLong(ctx, "osd-height")}, video {Mpv.GetLong(ctx, "width")}x{Mpv.GetLong(ctx, "height")}");
        Line($"defaults: sub-use-margins={Mpv.GetString(ctx, "sub-use-margins")} sub-ass-force-margins={Mpv.GetString(ctx, "sub-ass-force-margins")} sub-ass-override={Mpv.GetString(ctx, "sub-ass-override")} sub-scale-with-window={Mpv.GetString(ctx, "sub-scale-with-window")} sub-ass-use-video-data={Mpv.GetString(ctx, "sub-ass-use-video-data")}");
        Line("bbox = subtitle pixels (diff with sub-visibility=no): top..bottom in % of window height, text height in px; CUT = touches the window edge; MISSING = not on screen");

        foreach (var sub in subs)
        {
            Mpv.Command(ctx, "sub-add", sub, "select");
            Thread.Sleep(300);
            foreach (var (config, props) in Configs)
            {
                foreach (var (k, v) in props) SetProp(k, v);
                Line("");
                Line($"== {Path.GetFileName(sub)} / {config}");
                foreach (var s in States)
                {
                    SetProp("video-zoom", s.Zoom.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    SetProp("video-pan-x", s.PanX.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    SetProp("video-pan-y", s.PanY.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    SetProp("panscan", s.Panscan.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    Thread.Sleep(350);
                    var name = $"{Path.GetFileNameWithoutExtension(sub)}-{Slug(config)}-{Slug(s.Name)}";
                    var on = Path.Combine(dir, "shots", name + ".png");
                    var off = Path.Combine(dir, "shots", name + ".off.png");
                    Mpv.Command(ctx, "screenshot-to-file", on, "window");
                    SetProp("sub-visibility", "no");
                    Thread.Sleep(200);
                    Mpv.Command(ctx, "screenshot-to-file", off, "window");
                    SetProp("sub-visibility", "yes");
                    Line($"  {s.Name,-16} {Analyze(on, off)}");
                    File.Delete(off);
                }
                foreach (var (k, _) in props) Mpv.Command(ctx, "set", k, DefaultOf(k));
            }
            Mpv.Command(ctx, "sub-remove");
        }
        Mpv.mpv_terminate_destroy(ctx);
    }

    private static string DefaultOf(string prop) => prop switch
    {
        "sub-use-margins" => "yes",
        "sub-ass-force-margins" => "no",
        "sub-ass-override" => "scale",
        _ => throw new ArgumentException(prop),
    };

    private static string Analyze(string onPath, string offPath)
    {
        var (w, h, on) = Load(onPath);
        var (_, _, off) = Load(offPath);
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = (y * w + x) * 4;
            var d = Math.Abs(on[i] - off[i]) + Math.Abs(on[i + 1] - off[i + 1]) + Math.Abs(on[i + 2] - off[i + 2]);
            if (d < 60) continue;
            if (x < x0) x0 = x;
            if (x > x1) x1 = x;
            if (y < y0) y0 = y;
            if (y > y1) y1 = y;
        }
        if (x1 < 0) return "MISSING";
        var cut = x0 <= 0 || y0 <= 0 || x1 >= w - 1 || y1 >= h - 1 ? "  CUT" : "";
        return $"{100.0 * y0 / h,5:F1}%..{100.0 * y1 / h,5:F1}%  height {y1 - y0 + 1,4} px  width {x1 - x0 + 1,4} px{cut}";
    }

    private static (int W, int H, byte[] Px) Load(string path)
    {
        using var fs = File.OpenRead(path);
        var frame = BitmapFrame.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var px = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
        bgra.CopyPixels(px, bgra.PixelWidth * 4, 0);
        return (bgra.PixelWidth, bgra.PixelHeight, px);
    }

    private static string[] WriteSubtitles(string dir)
    {
        var srt = Path.Combine(dir, "plain.srt");
        File.WriteAllText(srt, "1\n00:00:00,000 --> 01:00:00,000\nНижняя строка субтитров\nSecond line, wrap check\n", new UTF8Encoding(false));
        var ass = Path.Combine(dir, "styled.ass");
        File.WriteAllText(ass, """
            [Script Info]
            ScriptType: v4.00+
            PlayResX: 1920
            PlayResY: 1080

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Default,Arial,64,&H0000FFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,3,0,2,40,40,50,1

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:00.00,1:00:00.00,Default,,0,0,0,,Styled ASS dialogue line
            """.Replace("\r\n", "\n"), new UTF8Encoding(false));
        var sign = Path.Combine(dir, "sign.ass");
        File.WriteAllText(sign, File.ReadAllText(ass).Replace("Styled ASS dialogue line", @"{\pos(960,300)}Sign at pos 960,300"), new UTF8Encoding(false));
        return [srt, ass, sign];
    }

    private static void WaitFor(int id, int timeoutMs)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            var ev = mpv_wait_event(ctx, 0.5);
            if (Marshal.ReadInt32(ev) == id) return;
        }
        throw new TimeoutException($"mpv event {id}");
    }

    private static void SetProp(string name, string value) => Check(mpv_set_property_string(ctx, name, value), $"{name}={value}");

    private static void Check(int rc, string what)
    {
        if (rc < 0) throw new InvalidOperationException($"mpv {what}: {rc}");
    }

    private static string Slug(string s) => new(s.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());

    private static void Line(string s) => report.WriteLine(s);

    [LibraryImport("libmpv-2.dll")] private static partial nint mpv_wait_event(nint ctx, double timeout);
    [LibraryImport("libmpv-2.dll", StringMarshalling = StringMarshalling.Utf8)] private static partial int mpv_set_property_string(nint ctx, string name, string data);
}
