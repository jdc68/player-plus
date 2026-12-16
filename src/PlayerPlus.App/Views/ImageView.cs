using System.Windows;
using System.Windows.Media;
using PlayerPlus.Imaging;

namespace PlayerPlus.App.Views;

public sealed record PhotoPicture(string Path, ImageSource Bitmap, int Width, int Height, PhotoOrientation Orientation, bool IsPreview);

public sealed class ImageView : FrameworkElement
{
    public ImageView()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public PhotoPicture? Picture { get; private set; }

    public void Show(PhotoPicture? picture)
    {
        Picture = picture;
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateVisual();

    // fit to the view, never above 100% in device pixels; a preview fills the place of the full photo
    protected override void OnRender(DrawingContext dc)
    {
        if (Picture is not { } p || ActualWidth <= 0 || ActualHeight <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var swap = p.Orientation.SwapsSides();
        double w = swap ? p.Height : p.Width, h = swap ? p.Width : p.Height;
        double boxW = ActualWidth * dpi.DpiScaleX, boxH = ActualHeight * dpi.DpiScaleY;
        var scale = Math.Min(1, Math.Min(boxW / w, boxH / h));
        double pw = Math.Round(w * scale), ph = Math.Round(h * scale);
        double px = Math.Round((boxW - pw) / 2), py = Math.Round((boxH - ph) / 2);
        var shown = new Rect(px / dpi.DpiScaleX, py / dpi.DpiScaleY, pw / dpi.DpiScaleX, ph / dpi.DpiScaleY);

        var (flip, angle) = p.Orientation.Transform();
        if (!flip && angle == 0)
        {
            dc.DrawImage(p.Bitmap, shown);
            return;
        }
        // the bitmap is drawn as stored around the same centre, then mirrored and turned into place
        double cx = shown.X + shown.Width / 2, cy = shown.Y + shown.Height / 2;
        var stored = swap ? new Rect(cx - shown.Height / 2, cy - shown.Width / 2, shown.Height, shown.Width) : shown;
        var m = Matrix.Identity;
        if (flip) m.ScaleAt(-1, 1, cx, cy);
        m.RotateAt(angle, cx, cy);
        dc.PushTransform(new MatrixTransform(m));
        dc.DrawImage(p.Bitmap, stored);
        dc.Pop();
    }
}
