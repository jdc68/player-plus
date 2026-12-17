namespace PlayerPlus.Imaging;

public readonly record struct Viewport(double ImageWidth, double ImageHeight, double ViewWidth, double ViewHeight, double Dpi, double Scale, double X, double Y)
{
    public const double MaxZoom = 10;

    // view = image * Scale + (X, Y), the image already upright; 1 is 100%, one image pixel on one screen pixel
    public double Zoom => Scale * Dpi;

    // the whole photo in the view, never above 100%
    public double FitScale => Math.Min(1 / Dpi, Math.Min(ViewWidth / ImageWidth, ViewHeight / ImageHeight));

    public double MaxScale => Math.Max(FitScale, MaxZoom / Dpi);

    public bool IsFit => Scale <= FitScale * 1.0001;

    public static Viewport Fit(double imageWidth, double imageHeight, double viewWidth, double viewHeight, double dpi)
    {
        var v = new Viewport(imageWidth, imageHeight, viewWidth, viewHeight, dpi, 1, 0, 0);
        return (v with { Scale = v.FitScale }).Clamped();
    }

    public Viewport Fitted() => (this with { Scale = FitScale }).Clamped();

    public Viewport Resized(double viewWidth, double viewHeight)
    {
        var wasFit = IsFit;
        var v = this with { ViewWidth = viewWidth, ViewHeight = viewHeight };
        return wasFit ? v.Fitted() : (v with { Scale = Math.Clamp(Scale, v.FitScale, v.MaxScale) }).Clamped();
    }

    // the image point under (viewX, viewY) stays there
    public Viewport ZoomAt(double scale, double viewX, double viewY)
    {
        scale = Math.Clamp(scale, FitScale, MaxScale);
        double ix = (viewX - X) / Scale, iy = (viewY - Y) / Scale;
        return (this with { Scale = scale, X = viewX - ix * scale, Y = viewY - iy * scale }).Clamped();
    }

    public Viewport PanBy(double dx, double dy) => (this with { X = X + dx, Y = Y + dy }).Clamped();

    // a photo smaller than the view sits in the middle, a bigger one never shows a gap at its edge; whole screen pixels keep 100% sharp
    public Viewport Clamped() => this with { X = Axis(X, ImageWidth * Scale, ViewWidth), Y = Axis(Y, ImageHeight * Scale, ViewHeight) };

    // the part of the image in the view, in image pixels
    public (double X, double Y, double Width, double Height) Visible
    {
        get
        {
            double x0 = Math.Max(0, -X / Scale), y0 = Math.Max(0, -Y / Scale);
            double x1 = Math.Min(ImageWidth, (ViewWidth - X) / Scale), y1 = Math.Min(ImageHeight, (ViewHeight - Y) / Scale);
            return (x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }
    }

    public (double X, double Y) ToImage(double viewX, double viewY) => ((viewX - X) / Scale, (viewY - Y) / Scale);

    private double Axis(double offset, double content, double view)
    {
        var o = content <= view ? (view - content) / 2 : Math.Clamp(offset, view - content, 0);
        return Math.Round(o * Dpi) / Dpi;
    }
}
