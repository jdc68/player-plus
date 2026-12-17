using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public sealed class VideoViewTests
{
    // a 4:3 frame in a 16:9 window
    private static VideoView Fit() => VideoView.Base(640, 480, 1600, 900, fill: false);

    [Fact]
    public void Fit_grows_a_small_frame_and_centres_it()
    {
        var v = Fit();
        Assert.Equal(900 / 480.0, v.Scale, 6);
        Assert.Equal((1600 - 640 * v.Scale) / 2, v.X, 6);
        Assert.Equal(0, v.Y, 6);
        Assert.True(v.IsFit);
        Assert.Equal((0, 0, 0), v.ToMpv());
    }

    [Fact]
    public void Fill_covers_the_window()
    {
        var v = VideoView.Base(640, 480, 1600, 900, fill: true);
        Assert.Equal(2.5, v.Scale, 6);
        Assert.True(v.IsFill);
        Assert.False(v.IsFit);
        Assert.Equal(0, v.X, 6);
        Assert.Equal((900 - 480 * 2.5) / 2, v.Y, 6);
        var (zoom, panX, panY) = v.ToMpv();
        Assert.Equal(Math.Log2(2.5 / (900 / 480.0)), zoom, 6);
        Assert.Equal(0, panX, 6);
        Assert.Equal(0, panY, 6);
    }

    [Fact]
    public void Zoom_keeps_the_point_under_the_cursor()
    {
        var v = Fit();
        var (fx, fy) = ((300 - v.X) / v.Scale, (200 - v.Y) / v.Scale);
        var z = v.ZoomAt(v.Scale * 3, 300, 200);
        Assert.Equal(300, z.X + fx * z.Scale, 6);
        Assert.Equal(200, z.Y + fy * z.Scale, 6);
    }

    [Fact]
    public void Zoom_stays_between_fit_and_ten_times()
    {
        var v = Fit();
        Assert.Equal(v.FitScale, v.ZoomAt(0.1, 800, 450).Scale, 6);
        Assert.Equal(VideoView.MaxZoom, v.ZoomAt(100, 800, 450).Scale, 6);
    }

    [Fact]
    public void Pan_never_shows_a_gap()
    {
        var z = Fit().ZoomAt(5, 800, 450);
        var left = z.PanBy(100000, 100000);
        Assert.Equal(0, left.X, 6);
        Assert.Equal(0, left.Y, 6);
        var right = z.PanBy(-100000, -100000);
        Assert.Equal(1600 - 640 * 5, right.X, 6);
        Assert.Equal(900 - 480 * 5, right.Y, 6);
    }

    [Fact]
    public void Mpv_pan_points_at_the_shown_middle()
    {
        var z = Fit().ZoomAt(4, 800, 450).PanBy(-1000, 0);
        var (_, panX, panY) = z.ToMpv();
        double w = 640 * 4;
        // the frame's middle sits this far from the window's middle, in parts of the zoomed frame
        Assert.Equal((z.X + w / 2 - 800) / w, panX, 6);
        Assert.Equal(0, panY, 6);
    }

    [Fact]
    public void Resize_keeps_fit_fill_and_the_seen_middle()
    {
        Assert.True(Fit().Resized(800, 800).IsFit);
        Assert.True(VideoView.Base(640, 480, 1600, 900, fill: true).Resized(900, 1600).IsFill);
        var z = Fit().ZoomAt(4, 400, 300);
        var (fx, fy) = ((800 - z.X) / z.Scale, (450 - z.Y) / z.Scale);
        var r = z.Resized(1200, 700);
        Assert.Equal(600, r.X + fx * r.Scale, 6);
        Assert.Equal(350, r.Y + fy * r.Scale, 6);
    }
}
