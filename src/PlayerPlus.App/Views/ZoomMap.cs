using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PlayerPlus.Imaging;

namespace PlayerPlus.App.Views;

public sealed class ZoomMap : FrameworkElement
{
    private const double Box = 160;

    private static readonly Brush Shade = Frozen(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)));
    private static readonly Pen Frame = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF))), 1));
    private static readonly Brush Blank = Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x80, 0x80)));
    private static readonly Pen Seen = Frozen(new Pen(Brushes.White, 1.5));

    private readonly DispatcherTimer idle = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private PhotoPicture? picture;
    // a video has no still to draw, only its outline
    private bool frameOnly;
    private Viewport view;
    private bool shown;

    public ZoomMap()
    {
        IsHitTestVisible = false;
        Opacity = 0;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        idle.Tick += (_, _) => Fade(false);
    }

    // shows while zoomed and moving, fades after a quiet moment
    public void Update(PhotoPicture? picture, Viewport view)
    {
        if (picture == null || view.ImageWidth <= 0 || view.IsFit)
        {
            idle.Stop();
            Fade(false);
            return;
        }
        frameOnly = false;
        var resized = this.picture != picture || view.ImageWidth != this.view.ImageWidth || view.ImageHeight != this.view.ImageHeight;
        this.picture = picture;
        this.view = view;
        if (resized) InvalidateMeasure();
        InvalidateVisual();
        Fade(true);
        idle.Stop();
        idle.Start();
    }

    public void UpdateFrame(Viewport view, bool show)
    {
        if (!show || view.ImageWidth <= 0)
        {
            idle.Stop();
            Fade(false);
            return;
        }
        var resized = !frameOnly || view.ImageWidth != this.view.ImageWidth || view.ImageHeight != this.view.ImageHeight;
        frameOnly = true;
        picture = null;
        this.view = view;
        if (resized) InvalidateMeasure();
        InvalidateVisual();
        Fade(true);
        idle.Stop();
        idle.Start();
    }

    private double MapScale => view.ImageWidth > 0 ? Math.Min(Box / view.ImageWidth, Box / view.ImageHeight) : 0;

    protected override Size MeasureOverride(Size available) =>
        picture == null && !frameOnly ? default : new Size(Math.Round(view.ImageWidth * MapScale), Math.Round(view.ImageHeight * MapScale));

    protected override void OnRender(DrawingContext dc)
    {
        if ((picture == null && !frameOnly) || MapScale <= 0) return;
        var s = MapScale;
        var all = new Rect(0, 0, view.ImageWidth * s, view.ImageHeight * s);
        if (picture is { } p)
        {
            dc.PushTransform(new ScaleTransform(s, s));
            dc.PushTransform(ImageView.Orient(p));
            dc.DrawImage(p.Bitmap, new Rect(0, 0, p.Width, p.Height));
            dc.Pop();
            dc.Pop();
        }
        else
        {
            dc.DrawRectangle(Blank, null, all);
        }

        var (x, y, w, h) = view.Visible;
        var seen = new Rect(x * s, y * s, w * s, h * s);
        dc.DrawGeometry(Shade, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(seen)));
        dc.DrawRectangle(null, Frame, all);
        dc.DrawRectangle(null, Seen, seen);
    }

    private void Fade(bool show)
    {
        if (shown == show) return;
        shown = show;
        BeginAnimation(OpacityProperty, new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 120 : 300)));
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
