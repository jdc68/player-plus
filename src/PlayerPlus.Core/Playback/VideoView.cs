namespace PlayerPlus.Core.Playback;

// all in screen pixels: view = frame * Scale + (X, Y); a Scale of 1 is 100%
public readonly record struct VideoView(double FrameWidth, double FrameHeight, double ViewWidth, double ViewHeight, double Scale, double X, double Y)
{
    public const double MaxZoom = 10;

    // unlike a photo, a small video grows to the window
    public double FitScale => Math.Min(ViewWidth / FrameWidth, ViewHeight / FrameHeight);

    // no black bars, the edges cut off
    public double FillScale => Math.Max(ViewWidth / FrameWidth, ViewHeight / FrameHeight);

    public double MaxScale => Math.Max(FillScale, MaxZoom);

    public bool IsFit => Scale <= FitScale * 1.0001;

    public bool IsFill => Math.Abs(Scale / FillScale - 1) < 0.0001;

    public bool IsValid => FrameWidth > 0 && FrameHeight > 0 && ViewWidth > 0 && ViewHeight > 0;

    public static VideoView Base(double frameWidth, double frameHeight, double viewWidth, double viewHeight, bool fill)
    {
        var v = new VideoView(frameWidth, frameHeight, viewWidth, viewHeight, 1, 0, 0);
        return v.Based(fill);
    }

    public VideoView Based(bool fill)
    {
        var scale = fill ? FillScale : FitScale;
        return (this with { Scale = scale, X = (ViewWidth - FrameWidth * scale) / 2, Y = (ViewHeight - FrameHeight * scale) / 2 }).Clamped();
    }

    // the frame point under (viewX, viewY) stays there
    public VideoView ZoomAt(double scale, double viewX, double viewY)
    {
        scale = Math.Clamp(scale, FitScale, MaxScale);
        double fx = (viewX - X) / Scale, fy = (viewY - Y) / Scale;
        return (this with { Scale = scale, X = viewX - fx * scale, Y = viewY - fy * scale }).Clamped();
    }

    public VideoView PanBy(double dx, double dy) => (this with { X = X + dx, Y = Y + dy }).Clamped();

    // fit and fill stay so, a zoom keeps the middle of what was seen
    public VideoView Resized(double viewWidth, double viewHeight)
    {
        var v = this with { ViewWidth = viewWidth, ViewHeight = viewHeight };
        if (IsFit) return v.Based(fill: false);
        if (IsFill) return v.Based(fill: true);
        double fx = (ViewWidth / 2 - X) / Scale, fy = (ViewHeight / 2 - Y) / Scale;
        var scale = Math.Clamp(Scale, v.FitScale, v.MaxScale);
        return (v with { Scale = scale, X = viewWidth / 2 - fx * scale, Y = viewHeight / 2 - fy * scale }).Clamped();
    }

    // a frame smaller than the view sits in the middle, a bigger one never shows a gap at its edge
    public VideoView Clamped() => this with { X = Axis(X, FrameWidth * Scale, ViewWidth), Y = Axis(Y, FrameHeight * Scale, ViewHeight) };

    // mpv zooms by powers of two from its fit size and pans by parts of the zoomed frame
    public (double Zoom, double PanX, double PanY) ToMpv()
    {
        double w = FrameWidth * Scale, h = FrameHeight * Scale;
        return (Math.Log2(Scale / FitScale), (X + w / 2 - ViewWidth / 2) / w, (Y + h / 2 - ViewHeight / 2) / h);
    }

    private static double Axis(double offset, double content, double view) =>
        content <= view ? (view - content) / 2 : Math.Clamp(offset, view - content, 0);
}
