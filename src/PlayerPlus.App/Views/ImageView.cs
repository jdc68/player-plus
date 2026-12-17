using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PlayerPlus.Imaging;

namespace PlayerPlus.App.Views;

public sealed record PhotoPicture(string Path, ImageSource Bitmap, int Width, int Height, PhotoOrientation Orientation, bool IsPreview,
    MissingCodec? Missing = null, bool Animated = false)
{
    // Width and Height are the stored photo, the bitmap may be a smaller copy
    public bool IsFull => !IsPreview && Bitmap is BitmapSource b && b.PixelWidth >= Width;
}

public sealed class ImageView : FrameworkElement
{
    private const double AnimationMs = 120;
    // spike 0.5: the full frame takes over from 50%, or once the screen copy is stretched twice
    private const double FullFromZoom = 0.5;
    private const double PixelFromZoom = 3;

    private const double CheckerSize = 8;

    private readonly MatrixTransform transform = new();
    // tiles keep their size on screen at any zoom
    private readonly ScaleTransform checkerScale = new();
    private readonly DrawingBrush checker;
    private Viewport view;
    private Viewport start;
    private Viewport target;
    private long animationStarted;
    private bool animating;
    private readonly List<double> frames = [];
    private long lastFrame;
    private PhotoPicture? full;
    private bool fullWanted;
    private (PhotoPicture? Picture, BitmapScalingMode Mode) drawn;
    // as in the file; Picture carries the turned one
    private PhotoOrientation stored;
    private bool fresh = true;

    public ImageView()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        var dark = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1C));
        var light = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A));
        dark.Freeze();
        light.Freeze();
        var squares = new GeometryGroup { Children = { new RectangleGeometry(new Rect(0, 0, CheckerSize, CheckerSize)), new RectangleGeometry(new Rect(CheckerSize, CheckerSize, CheckerSize, CheckerSize)) } };
        var tile = new DrawingGroup { Children = { new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(0, 0, CheckerSize * 2, CheckerSize * 2))), new GeometryDrawing(light, null, squares) } };
        tile.Freeze();
        checker = new DrawingBrush(tile)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, CheckerSize * 2, CheckerSize * 2),
            ViewportUnits = BrushMappingMode.Absolute,
            Stretch = System.Windows.Media.Stretch.None,
            Transform = checkerScale,
        };
        RenderOptions.SetCachingHint(checker, CachingHint.Cache);
    }

    public PhotoPicture? Picture { get; private set; }

    public Viewport View => view;

    public bool IsZoomed => HasView && !target.IsFit;

    public bool IsFit => !HasView || target.IsFit;

    public double TargetZoom => HasView ? target.Zoom : 1;

    public bool PixelMode
    {
        get;
        set
        {
            field = value;
            Apply();
        }
    }

    // the view moved: zoom, pan, resize or another picture
    public event Action? ViewChanged;

    // zoomed past the screen copy for the first time on this photo
    public event Action<string>? FullWanted;

    // a smoothness sample: the frame intervals of one animation
    public event Action<IReadOnlyList<double>, double>? Animated;

    private bool HasView => view.ImageWidth > 0 && view.ViewWidth > 0 && view.ViewHeight > 0;

    // the turn against the file, clockwise degrees
    public int Turn => Picture is { } p ? (p.Orientation.Transform().Angle - stored.Transform().Angle + 360) % 360 : 0;

    // the same photo keeps its zoom and turn when the frame replaces the preview
    public void Show(PhotoPicture? picture)
    {
        var same = picture != null && Picture != null && string.Equals(picture.Path, Picture.Path, StringComparison.OrdinalIgnoreCase);
        if (picture != null && same && !fresh) picture = picture with { Orientation = Picture!.Orientation };
        else if (picture != null) stored = picture.Orientation;
        var turned = same && picture!.Orientation != Picture!.Orientation;
        fresh = picture == null;
        Picture = picture;
        if (!same)
        {
            full = null;
            fullWanted = false;
        }
        if (!same || turned) Refit();
        Apply(force: true);
    }

    // a turn goes back to fit
    public void Rotate(int quarterTurns)
    {
        if (Picture is not { } p) return;
        Picture = p with { Orientation = p.Orientation.Rotated(quarterTurns) };
        Refit();
        Apply(force: true);
    }

    public void RotationSaved()
    {
        if (Picture != null) stored = Picture.Orientation;
    }

    public void ShowFull(PhotoPicture picture)
    {
        if (Picture == null || !string.Equals(picture.Path, Picture.Path, StringComparison.OrdinalIgnoreCase)) return;
        full = picture;
        Apply();
    }

    // back to fit for the next file, turn included; true if a full frame was let go
    public bool Reset()
    {
        fresh = true;
        var held = full != null;
        full = null;
        fullWanted = false;
        Refit();
        Apply();
        return held;
    }

    public void ZoomBy(double factor, Point? anchor = null)
    {
        if (!HasView) return;
        var a = anchor ?? Centre;
        AnimateTo(view.ZoomAt(target.Scale * factor, a.X, a.Y));
    }

    // 1 is 100%
    public void ZoomTo(double zoom, Point? anchor = null)
    {
        if (!HasView) return;
        var a = anchor ?? Centre;
        AnimateTo(view.ZoomAt(zoom / view.Dpi, a.X, a.Y));
    }

    public void ZoomFit()
    {
        if (HasView) AnimateTo(view.ZoomAt(view.FitScale, Centre.X, Centre.Y));
    }

    // a drag follows the mouse at once, keys glide
    public void PanBy(double dx, double dy, bool animate = false)
    {
        if (!HasView) return;
        if (animate)
        {
            AnimateTo(target.PanBy(dx, dy));
            return;
        }
        StopAnimation();
        view = target = view.PanBy(dx, dy);
        Apply();
    }

    private Point Centre => new(view.ViewWidth / 2, view.ViewHeight / 2);

    private void Refit()
    {
        StopAnimation();
        view = target = Fitted();
    }

    private Viewport Fitted()
    {
        if (Picture is not { } p || ActualWidth <= 0 || ActualHeight <= 0) return default;
        var swap = p.Orientation.SwapsSides();
        return Viewport.Fit(swap ? p.Height : p.Width, swap ? p.Width : p.Height, ActualWidth, ActualHeight, VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (HasView)
        {
            StopAnimation();
            view = target = target.Resized(ActualWidth, ActualHeight);
        }
        else
        {
            view = target = Fitted();
        }
        Apply();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        Refit();
        Apply(force: true);
    }

    private void AnimateTo(Viewport to)
    {
        if (to == target && !animating) return;
        start = view;
        target = to;
        animationStarted = Stopwatch.GetTimestamp();
        if (!animating)
        {
            animating = true;
            frames.Clear();
            lastFrame = 0;
            CompositionTarget.Rendering += OnFrame;
        }
        WantFull();
    }

    private void StopAnimation()
    {
        if (!animating) return;
        animating = false;
        CompositionTarget.Rendering -= OnFrame;
        view = target;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetTimestamp();
        if (lastFrame != 0) frames.Add(Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds);
        lastFrame = now;
        var t = Math.Min(1, Stopwatch.GetElapsedTime(animationStarted, now).TotalMilliseconds / AnimationMs);
        if (t >= 1)
        {
            animating = false;
            CompositionTarget.Rendering -= OnFrame;
            view = target;
            Animated?.Invoke(frames, target.Zoom);
        }
        else
        {
            view = Between(start, target, 1 - Math.Pow(1 - t, 3));
        }
        Apply();
    }

    // scale glides evenly in log space; offsets follow the scale, so a zoom about a point keeps that point
    private static Viewport Between(Viewport a, Viewport b, double e)
    {
        var scale = Math.Exp(Math.Log(a.Scale) + (Math.Log(b.Scale) - Math.Log(a.Scale)) * e);
        var k = Math.Abs(b.Scale - a.Scale) > 1e-9 ? (scale - a.Scale) / (b.Scale - a.Scale) : e;
        return (a with { Scale = scale, X = a.X + (b.X - a.X) * k, Y = a.Y + (b.Y - a.Y) * k }).Clamped();
    }

    private void WantFull()
    {
        if (fullWanted || full != null || Picture is not { } p || p.IsFull || target.IsFit) return;
        fullWanted = true;
        FullWanted?.Invoke(p.Path);
    }

    private void Apply(bool force = false)
    {
        transform.Matrix = HasView ? new Matrix(view.Scale, 0, 0, view.Scale, view.X, view.Y) : Matrix.Identity;
        checkerScale.ScaleX = checkerScale.ScaleY = HasView ? 1 / view.Scale : 1;
        var source = Source();
        if (force || source != drawn)
        {
            drawn = source;
            RenderOptions.SetBitmapScalingMode(this, source.Mode);
            InvalidateVisual();
        }
        ViewChanged?.Invoke();
    }

    // the screen copy below 50%, the full frame above it; pixels stay square in pixel mode
    private (PhotoPicture? Picture, BitmapScalingMode Mode) Source()
    {
        if (Picture is not { } p || !HasView) return (null, BitmapScalingMode.HighQuality);
        var sharp = full ?? (p.IsFull ? p : null);
        if (PixelMode && sharp != null && view.Zoom >= PixelFromZoom) return (sharp, BitmapScalingMode.NearestNeighbor);
        if (full != null && (view.Zoom >= FullFromZoom || Stretch(p) >= 2)) return (full, BitmapScalingMode.Linear);
        return (p, BitmapScalingMode.HighQuality);
    }

    // screen pixels per bitmap pixel
    private double Stretch(PhotoPicture p) => p.Bitmap is BitmapSource b && b.PixelWidth > 0 ? view.Zoom * p.Width / b.PixelWidth : 1;

    protected override void OnRender(DrawingContext dc)
    {
        if (drawn.Picture is not { } shown || Picture is not { } p) return;
        dc.PushTransform(transform);
        // see-through pixels show a checkerboard, not the window
        if (shown.Bitmap is BitmapSource { Format: var format } && format == PixelFormats.Pbgra32)
            dc.DrawRectangle(checker, null, new Rect(0, 0, view.ImageWidth, view.ImageHeight));
        dc.PushTransform(Orient(p));
        dc.DrawImage(shown.Bitmap, new Rect(0, 0, p.Width, p.Height));
        dc.Pop();
        dc.Pop();
    }

    // the bitmap as stored, mirrored and turned so the photo stands upright from the origin
    internal static MatrixTransform Orient(PhotoPicture p)
    {
        var (flip, angle) = p.Orientation.Transform();
        var m = Matrix.Identity;
        if (flip) m.Scale(-1, 1);
        m.Rotate(angle);
        var a = m.Transform(new Point(0, 0));
        var b = m.Transform(new Point(p.Width, p.Height));
        m.Translate(-Math.Min(a.X, b.X), -Math.Min(a.Y, b.Y));
        var t = new MatrixTransform(m);
        t.Freeze();
        return t;
    }
}
