using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using PlayerPlus.Core.Input;
using PlayerPlus.Core.Playback;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private const double VideoZoomMs = 120;

    // what mpv shows now, and where an animation goes
    private VideoView videoShown;
    private VideoView videoTarget;
    private VideoView videoFrom;
    private long videoZoomStarted;
    private bool videoAnimating;

    private void WireVideoZoom()
    {
        MediaHost.FrameSized += ResetVideoZoom;
        MediaHost.SizeChanged += (_, _) =>
        {
            if (!videoTarget.IsValid) return;
            var (w, h) = MediaHost.PixelSize;
            if (w <= 0 || h <= 0) return;
            StopVideoZoom();
            ShowVideo(videoTarget = videoTarget.Resized(w, h), map: false);
        };
    }

    private bool VideoZoomed => videoTarget.IsValid && !videoTarget.IsFit;

    // the zoom in hand, or fit when nothing was zoomed yet
    private VideoView? CurrentVideo()
    {
        if (videoTarget.IsValid) return videoTarget;
        if (MediaHost.ShownSize() is not { } frame) return null;
        var (w, h) = MediaHost.PixelSize;
        return w > 0 && h > 0 ? VideoView.Base(frame.Width, frame.Height, w, h, fill: false) : null;
    }

    // a new file, shape or rotation starts at fit, or at fill while it's on
    private void ResetVideoZoom()
    {
        StopVideoZoom();
        videoTarget = default;
        if (VideoShown && CurrentVideo() is { } fit) ShowVideo(videoTarget = fit.Based(App.Settings.Current.VideoFill), map: false);
        else
        {
            videoShown = default;
            chrome?.UpdateVideoZoom(default, map: false);
        }
    }

    private void ZoomVideo(Command command, Point? anchor = null, double factor = ZoomStep)
    {
        if (CurrentVideo() is not { } v) return;
        var at = anchor ?? CursorOnVideo() ?? new Point(v.ViewWidth / 2, v.ViewHeight / 2);
        double dx = v.ViewWidth * PanStep, dy = v.ViewHeight * PanStep;
        switch (command)
        {
            case Command.ZoomIn: AnimateVideo(v.ZoomAt(v.Scale * factor, at.X, at.Y)); break;
            case Command.ZoomOut: AnimateVideo(v.ZoomAt(v.Scale / factor, at.X, at.Y)); break;
            case Command.Zoom100: AnimateVideo(v.ZoomAt(1, at.X, at.Y)); break;
            case Command.ZoomFit:
                SetFill(false);
                AnimateVideo(v.Based(fill: false));
                break;
            case Command.FitFill:
                var fill = !App.Settings.Current.VideoFill;
                SetFill(fill);
                AnimateVideo(v.Based(fill));
                break;
            // as on a photo: the view goes where the arrow points
            case Command.PanLeft: AnimateVideo(v.PanBy(dx, 0)); return;
            case Command.PanRight: AnimateVideo(v.PanBy(-dx, 0)); return;
            case Command.PanUp: AnimateVideo(v.PanBy(0, dy)); return;
            case Command.PanDown: AnimateVideo(v.PanBy(0, -dy)); return;
            default: return;
        }
        chrome?.ShowToast(videoTarget.IsFit ? "Fit" : videoTarget.IsFill ? "Fill" : $"Zoom {videoTarget.Scale * 100:0}%");
    }

    // the zoom badge's menu: 1, 2 and 4 are 100%, 200% and 400%
    internal void ZoomVideoTo(double scale)
    {
        if (CurrentVideo() is not { } v) return;
        AnimateVideo(v.ZoomAt(scale, v.ViewWidth / 2, v.ViewHeight / 2));
        chrome?.ShowToast(videoTarget.IsFit ? "Fit" : $"Zoom {videoTarget.Scale * 100:0}%");
    }

    private void SetFill(bool fill)
    {
        if (App.Settings.Current.VideoFill == fill) return;
        App.Settings.Current.VideoFill = fill;
        SaveSettings();
    }

    private void PanVideo(Vector by)
    {
        if (CurrentVideo() is not { } v) return;
        StopVideoZoom();
        var dpi = VisualTreeHelper.GetDpi(MediaHost).DpiScaleX;
        ShowVideo(videoTarget = v.PanBy(by.X * dpi, by.Y * dpi), map: true);
    }

    private Point? VideoPoint(Point screen)
    {
        var p = MediaHost.PointFromScreen(screen);
        var dpi = VisualTreeHelper.GetDpi(MediaHost).DpiScaleX;
        return p.X >= 0 && p.Y >= 0 && p.X < MediaHost.ActualWidth && p.Y < MediaHost.ActualHeight ? new Point(p.X * dpi, p.Y * dpi) : null;
    }

    private Point? CursorOnVideo()
    {
        if (!IsActive) return null;
        var (x, y) = User32.CursorPos();
        return VideoPoint(new Point(x, y));
    }

    private void AnimateVideo(VideoView to)
    {
        videoFrom = videoShown.IsValid && videoShown.FrameWidth == to.FrameWidth && videoShown.FrameHeight == to.FrameHeight ? videoShown : to;
        videoTarget = to;
        if (videoFrom == to)
        {
            ShowVideo(to, map: true);
            return;
        }
        videoZoomStarted = Stopwatch.GetTimestamp();
        if (videoAnimating) return;
        videoAnimating = true;
        CompositionTarget.Rendering += OnVideoZoomFrame;
    }

    private void OnVideoZoomFrame(object? sender, EventArgs e)
    {
        var t = Math.Min(1, Stopwatch.GetElapsedTime(videoZoomStarted).TotalMilliseconds / VideoZoomMs);
        var k = 1 - Math.Pow(1 - t, 3);
        // scale and offset move together, so the point under the cursor stays put
        var v = videoTarget with
        {
            Scale = videoFrom.Scale + (videoTarget.Scale - videoFrom.Scale) * k,
            X = videoFrom.X + (videoTarget.X - videoFrom.X) * k,
            Y = videoFrom.Y + (videoTarget.Y - videoFrom.Y) * k,
        };
        ShowVideo(t >= 1 ? videoTarget : v, map: true);
        if (t >= 1) StopVideoZoom();
    }

    private void StopVideoZoom()
    {
        if (!videoAnimating) return;
        videoAnimating = false;
        CompositionTarget.Rendering -= OnVideoZoomFrame;
    }

    private void ShowVideo(VideoView view, bool map)
    {
        videoShown = view;
        MediaHost.ShowVideoView(view);
        chrome?.UpdateVideoZoom(view, map);
    }
}
