using System.Windows;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Input;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private const double ZoomStep = 1.25;
    private const double PanStep = 0.15;

    // perf log only: the photo point under the wheel, checked when the zoom settles
    private (Point At, (double X, double Y) Image)? anchor;

    // the main window's map is hidden under mpv, so an animation uses the overlay's
    private void UpdateZoomMap()
    {
        var animation = AnimationShown && MediaHost.IsVisible;
        ZoomMap.Update(animation ? null : ImageHost.Picture, ImageHost.View);
        chrome?.ZoomMap.Update(animation ? ImageHost.Picture : null, ImageHost.View);
    }

    private void WireZoom()
    {
        photos.FullLoaded += picture => ImageHost.ShowFull(picture);
        ImageHost.FullWanted += path => photos.LoadFull(path);
        ImageHost.ViewChanged += () =>
        {
            UpdateZoomMap();
            if (AnimationShown) MediaHost.ShowView(ImageHost.View);
        };
        ImageHost.Animated += (frames, zoom) =>
        {
            PerfLog.Animated(frames, zoom);
            if (anchor is not { } a) return;
            anchor = null;
            var view = ImageHost.View;
            var after = view.ToImage(a.At.X, a.At.Y);
            PerfLog.Anchored(Math.Sqrt(Math.Pow(after.X - a.Image.X, 2) + Math.Pow(after.Y - a.Image.Y, 2)) * view.Zoom, zoom);
        };
    }

    internal bool CanPan => (state.Mode == ChromeMode.Photo && ImageHost.IsZoomed) || (VideoShown && VideoZoomed);

    internal void PanBy(Vector by)
    {
        if (VideoShown) PanVideo(by);
        else ImageHost.PanBy(by.X, by.Y);
    }

    // a wheel notch is one step; touchpad pinches come as Ctrl+wheel in small parts
    internal bool HandleWheel(int delta, Point screen)
    {
        var command = InputMap.Find(new Gesture(delta > 0 ? Gesture.WheelUp : Gesture.WheelDown, CurrentMods), Scope);
        if (command == Command.None) return false;
        // a song has nothing to zoom, its wheel stays the volume
        if (command is Command.ZoomIn or Command.ZoomOut && state.Mode == ChromeMode.Video && CurrentKind == MediaKind.Audio)
            command = command == Command.ZoomIn ? Command.VolumeUp : Command.VolumeDown;
        if (command is Command.ZoomIn or Command.ZoomOut && state.Mode == ChromeMode.Photo)
        {
            var at = ImageHost.PointFromScreen(screen);
            if (PerfLog.Enabled) anchor = (at, ImageHost.View.ToImage(at.X, at.Y));
            ImageHost.ZoomBy(Math.Pow(ZoomStep, delta / 120.0), at);
            ShowZoom();
        }
        else if (command is Command.ZoomIn or Command.ZoomOut && VideoShown)
        {
            ZoomVideo(command, VideoPoint(screen), Math.Pow(ZoomStep, Math.Abs(delta) / 120.0));
        }
        else
        {
            Run(command);
        }
        return true;
    }

    private void Zoom(Command command)
    {
        if (VideoShown)
        {
            ZoomVideo(command);
            return;
        }
        if (state.Mode != ChromeMode.Photo) return;
        var view = ImageHost.View;
        double dx = view.ViewWidth * PanStep, dy = view.ViewHeight * PanStep;
        switch (command)
        {
            case Command.ZoomIn: ImageHost.ZoomBy(ZoomStep, CursorOnPhoto()); break;
            case Command.ZoomOut: ImageHost.ZoomBy(1 / ZoomStep, CursorOnPhoto()); break;
            case Command.ZoomFit: ImageHost.ZoomFit(); break;
            case Command.Zoom100: ImageHost.ZoomTo(1, CursorOnPhoto()); break;
            // as in mpv: the picture moves the other way, the view goes where the arrow points
            case Command.PanLeft: ImageHost.PanBy(dx, 0, animate: true); return;
            case Command.PanRight: ImageHost.PanBy(-dx, 0, animate: true); return;
            case Command.PanUp: ImageHost.PanBy(0, dy, animate: true); return;
            case Command.PanDown: ImageHost.PanBy(0, -dy, animate: true); return;
            case Command.PixelMode:
                ImageHost.PixelMode = !ImageHost.PixelMode;
                chrome?.ShowToast(ImageHost.PixelMode ? "Pixel mode on (from 300%)" : "Pixel mode off");
                return;
        }
        ShowZoom();
    }

    // keys zoom toward the cursor as well when it rests on the photo, else toward the middle
    private Point? CursorOnPhoto()
    {
        if (!IsActive) return null;
        var (x, y) = User32.CursorPos();
        var p = ImageHost.PointFromScreen(new Point(x, y));
        return p.X >= 0 && p.Y >= 0 && p.X < ImageHost.ActualWidth && p.Y < ImageHost.ActualHeight ? p : null;
    }

    private void ShowZoom() => chrome?.ShowToast(ImageHost.IsFit ? "Fit" : $"Zoom {ImageHost.TargetZoom * 100:0}%");
}
