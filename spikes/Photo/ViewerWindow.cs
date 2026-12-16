using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PlayerPlus.Spikes.Photo;

internal sealed class ViewerWindow : Window
{
    private const double MaxZoom = 10;

    private readonly List<string> files;
    private readonly string? outDir;
    private readonly Grid stage = new() { ClipToBounds = true, Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x0D, 0x0D)) };
    private readonly Image image = new() { Stretch = Stretch.Uniform };
    private readonly MatrixTransform transform = new();
    private readonly TextBlock hud = new() { Foreground = Brushes.Gray, Margin = new Thickness(12), FontSize = 12, VerticalAlignment = VerticalAlignment.Bottom };

    private double scale = 1, tx, ty;
    private double targetScale = 1, targetTx, targetTy;
    private TimeSpan lastFrame;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastNow;
    private List<double>? recording;
    private Task<BitmapSource>? fullRes;
    private int index;
    private Point? dragFrom;
    private BitmapSource? screenBmp;

    public ViewerWindow(List<string> files, string? outDir)
    {
        this.files = files;
        this.outDir = outDir;
        Title = "Player+ photo spike";
        Width = 1600;
        Height = 1000;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = stage.Background;
        image.RenderTransform = transform;
        image.RenderTransformOrigin = new Point(0, 0);
        stage.Children.Add(image);
        stage.Children.Add(hud);
        Content = stage;

        CompositionTarget.Rendering += OnRendering;
        stage.MouseWheel += (_, e) => ZoomAt(e.GetPosition(image), targetScale * Math.Pow(1.25, e.Delta / 120.0));
        stage.MouseLeftButtonDown += (_, e) => { dragFrom = e.GetPosition(stage); stage.CaptureMouse(); };
        stage.MouseLeftButtonUp += (_, _) => { dragFrom = null; stage.ReleaseMouseCapture(); };
        stage.MouseMove += (_, e) =>
        {
            if (dragFrom is not { } from) return;
            var p = e.GetPosition(stage);
            Pan(p.X - from.X, p.Y - from.Y, immediate: true);
            dragFrom = p;
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.D0) ResetZoom();
            else if (e.Key == Key.D1) ZoomAt(new Point(image.ActualWidth / 2, image.ActualHeight / 2), FitToActual() * 1);
            else if (e.Key is Key.Right or Key.Space) Open((index + 1) % this.files.Count);
            else if (e.Key == Key.Left) Open((index + this.files.Count - 1) % this.files.Count);
        };
        Loaded += (_, _) =>
        {
            if (outDir != null) _ = SelfTest.RunAsync(this, files, outDir);
            else Open(0);
        };
    }

    public Image Image => image;
    public BitmapSource? FullRes { get; private set; }

    public double DpiScale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public int ScreenWidthPx => (int)Math.Round(ActualWidth * DpiScale);

    // scale relative to fit that shows the photo at 100%
    public double FitToActual()
    {
        var px = FullRes?.PixelWidth ?? (image.Source as BitmapSource)?.PixelWidth ?? 1;
        var meta = image.Tag is int w ? w : px;
        return meta / DpiScale / Math.Max(1, image.ActualWidth);
    }

    public void Open(int i)
    {
        index = i;
        var path = files[i];
        var sw = Stopwatch.StartNew();
        var info = Decoders.ReadInfo(path);
        var screen = Wic.DecodeScaled(path, info.Width, info.Height, Math.Min(info.Width, ScreenWidthPx), out _);
        image.Tag = info.Width;
        screenBmp = screen;
        image.Source = screen;
        FullRes = null;
        fullRes = null;
        SetState(1, 0, 0, immediate: true);
        hud.Text = $"{Path.GetFileName(path)}  {info.Width}×{info.Height}  screen decode {sw.ElapsedMilliseconds} ms";
    }

    public void SetState(double s, double x, double y, bool immediate)
    {
        targetScale = s;
        targetTx = x;
        targetTy = y;
        if (!immediate) return;
        scale = s;
        tx = x;
        ty = y;
        Apply();
    }

    public void ZoomAt(Point p, double newScale)
    {
        newScale = Math.Clamp(newScale, 1, Math.Max(1, FitToActual() * MaxZoom));
        var k = newScale / targetScale;
        targetTx = p.X * targetScale + targetTx - p.X * targetScale * k;
        targetTy = p.Y * targetScale + targetTy - p.Y * targetScale * k;
        targetScale = newScale;
        if (newScale > 1.01) EnsureFullRes();
    }

    public void ResetZoom() => SetState(1, 0, 0, immediate: false);

    public void Pan(double dx, double dy, bool immediate)
    {
        targetTx += dx;
        targetTy += dy;
        if (immediate)
        {
            tx = targetTx;
            ty = targetTy;
            Apply();
        }
    }

    public void EnsureFullRes()
    {
        if (fullRes != null || image.Tag is not int w || (image.Source as BitmapSource)?.PixelWidth >= w) return;
        var path = files[index];
        fullRes = Task.Run(() => Decoders.Decode(path, null));
        fullRes.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully && files[index] == path)
            {
                FullRes = t.Result;
                Apply();
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public Task<BitmapSource>? FullResTask => fullRes;

    public Vector PanVelocity { get; set; }

    public void StartRecording()
    {
        recording = [];
        lastNow = 0;
    }

    public List<double> StopRecording()
    {
        var r = recording ?? [];
        recording = null;
        return r;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var t = ((RenderingEventArgs)e).RenderingTime;
        var now = clock.Elapsed.TotalMilliseconds;
        if (t == lastFrame) return;
        var dt = lastNow == 0 ? 16 : now - lastNow;
        if (lastNow != 0) recording?.Add(dt);
        lastFrame = t;
        lastNow = now;
        if (PanVelocity != default)
        {
            targetTx += PanVelocity.X * dt / 1000;
            targetTy += PanVelocity.Y * dt / 1000;
        }

        var ease = 1 - Math.Exp(-dt / 45);
        if (Math.Abs(targetScale - scale) > 1e-4 || Math.Abs(targetTx - tx) > 0.05 || Math.Abs(targetTy - ty) > 0.05)
        {
            scale += (targetScale - scale) * ease;
            tx += (targetTx - tx) * ease;
            ty += (targetTy - ty) * ease;
            Apply();
        }
    }

    private void Apply()
    {
        transform.Matrix = new Matrix(scale, 0, 0, scale, tx, ty);
        // full-res only when it is shown at 50% or more, smaller zoom uses the screen-size copy
        if (FullRes != null && screenBmp != null)
        {
            var want = scale * image.ActualWidth * DpiScale / FullRes.PixelWidth >= 0.5 ? FullRes : screenBmp;
            if (!ReferenceEquals(image.Source, want)) image.Source = want;
        }
        var src = image.Source as BitmapSource;
        var pixelScale = src == null ? 1 : scale * image.ActualWidth * DpiScale / src.PixelWidth;
        // HighQuality builds mipmaps, too slow for a 100 MP texture
        var highQuality = pixelScale < 1 && !ReferenceEquals(src, FullRes);
        RenderOptions.SetBitmapScalingMode(image, highQuality ? BitmapScalingMode.HighQuality : BitmapScalingMode.Linear);
    }

    public bool Settled => Math.Abs(targetScale - scale) < 1e-3 && Math.Abs(targetTx - tx) < 0.5 && Math.Abs(targetTy - ty) < 0.5;
}
