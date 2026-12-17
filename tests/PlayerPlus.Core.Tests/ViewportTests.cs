using PlayerPlus.Imaging;

namespace PlayerPlus.Core.Tests;

public sealed class ViewportTests
{
    [Fact]
    public void Fit_centres_the_whole_photo()
    {
        var v = Viewport.Fit(6000, 4000, 1200, 600, 1);
        Assert.Equal(0.15, v.Scale, 6);
        Assert.Equal(150, v.X, 6);
        Assert.Equal(0, v.Y, 6);
        Assert.True(v.IsFit);
    }

    [Fact]
    public void Small_photo_fits_at_100_percent_in_screen_pixels()
    {
        var v = Viewport.Fit(400, 300, 1200, 800, 1.5);
        Assert.Equal(1, v.Zoom, 6);
        Assert.Equal(400 / 1.5, v.Scale * 400, 6);
    }

    [Theory]
    [InlineData(300, 200)]
    [InlineData(1000, 500)]
    [InlineData(612.5, 333.25)]
    public void Point_under_the_cursor_stays(double cx, double cy)
    {
        var v = Viewport.Fit(6000, 4000, 1200, 800, 1.25);
        var before = v.ToImage(cx, cy);
        var z = v.ZoomAt(v.Scale * 3, cx, cy);
        var after = z.ToImage(cx, cy);
        // offsets snap to whole screen pixels
        var tolerance = 1 / (z.Scale * z.Dpi);
        Assert.InRange(after.X - before.X, -tolerance, tolerance);
        Assert.InRange(after.Y - before.Y, -tolerance, tolerance);
    }

    [Fact]
    public void Zoom_stays_between_fit_and_1000_percent()
    {
        var v = Viewport.Fit(6000, 4000, 1200, 800, 1);
        Assert.Equal(v.FitScale, v.ZoomAt(v.Scale / 4, 600, 400).Scale, 9);
        Assert.Equal(10, v.ZoomAt(1000, 600, 400).Zoom, 6);
    }

    [Fact]
    public void Pan_stops_at_the_edges()
    {
        var v = Viewport.Fit(6000, 4000, 1200, 800, 1).ZoomAt(1, 600, 400);
        var left = v.PanBy(100000, 100000);
        Assert.Equal((0.0, 0.0), (left.X, left.Y));
        var right = v.PanBy(-100000, -100000);
        Assert.Equal((1200 - 6000.0, 800 - 4000.0), (right.X, right.Y));
        Assert.Equal((4800.0, 3200.0, 1200.0, 800.0), right.Visible);
    }

    [Fact]
    public void Narrow_side_stays_centred_while_zoomed()
    {
        // a tall photo at 25%: 500 wide in a 1200 wide view
        var v = Viewport.Fit(2000, 8000, 1200, 800, 1).ZoomAt(0.25, 600, 400).PanBy(300, 0);
        Assert.Equal(350, v.X, 6);
    }

    [Fact]
    public void Resize_refits_a_fitted_photo_and_keeps_a_zoomed_one()
    {
        var fit = Viewport.Fit(6000, 4000, 1200, 800, 1).Resized(600, 400);
        Assert.True(fit.IsFit);
        Assert.Equal(0.1, fit.Scale, 6);
        var zoomed = Viewport.Fit(6000, 4000, 1200, 800, 1).ZoomAt(1, 600, 400).Resized(600, 400);
        Assert.Equal(1, zoomed.Scale, 6);
    }
}
