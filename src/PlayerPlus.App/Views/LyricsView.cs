using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PlayerPlus.Core.Playback;

namespace PlayerPlus.App.Views;

public sealed class LyricsView : Border
{
    private const double ScrollMs = 350;
    // the words stay where the wheel left them for a while
    private static readonly TimeSpan HandsOff = TimeSpan.FromSeconds(4);

    private readonly StackPanel rows = new() { VerticalAlignment = VerticalAlignment.Top };
    private readonly TranslateTransform shift = new();
    private IReadOnlyList<LyricLine> lines = [];
    private int current = -1;
    private double offset;
    private DateTime scrolled;

    public LyricsView()
    {
        ClipToBounds = true;
        // the gaps between the lines take the wheel too
        Background = Brushes.Transparent;
        rows.RenderTransform = shift;
        // a Canvas gives the lines all the height they ask for
        var canvas = new Canvas();
        canvas.Children.Add(rows);
        Child = canvas;
        OpacityMask = new LinearGradientBrush(
        [
            new(Colors.Transparent, 0), new(Colors.Black, 0.12), new(Colors.Black, 0.88), new(Colors.Transparent, 1),
        ], new Point(0, 0), new Point(0, 1));
        SizeChanged += (_, _) =>
        {
            rows.Width = ActualWidth;
            UpdateLayout();
            Follow(animate: false);
        };
    }

    public event Action<double>? Picked;

    public double TextSize { get; set; } = 20;

    public void Show(IReadOnlyList<LyricLine> words)
    {
        lines = words;
        current = -1;
        scrolled = default;
        rows.Children.Clear();
        foreach (var line in words)
        {
            var row = new TextBlock
            {
                Text = line.Text.Length > 0 ? line.Text : " ",
                TextWrapping = TextWrapping.Wrap,
                FontSize = TextSize,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(0, 6, 0, 6),
                Foreground = (Brush)FindResource(line.Time == null ? "Brush.Text" : "Brush.TextFaint"),
            };
            if (line.Time is { } time)
            {
                row.Cursor = Cursors.Hand;
                row.MouseLeftButtonDown += (_, e) =>
                {
                    e.Handled = true;
                    scrolled = default;
                    Picked?.Invoke(time);
                };
            }
            rows.Children.Add(row);
        }
        UpdateLayout();
        Follow(animate: false);
    }

    public void Update(double time)
    {
        if (lines.Count == 0 || lines[0].Time == null) return;
        var now = Lyrics.At(lines, time);
        if (now == current) return;
        Paint(current, "Brush.TextFaint");
        current = now;
        Paint(current, "Brush.Text");
        if (DateTime.UtcNow - scrolled > HandsOff) Follow(animate: true);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        scrolled = DateTime.UtcNow;
        ScrollTo(offset + e.Delta / 120.0 * 60, animate: true);
    }

    private void Paint(int index, string brush)
    {
        if (index >= 0) ((TextBlock)rows.Children[index]).Foreground = (Brush)FindResource(brush);
    }

    // the sung line sits a little above the middle; words without times start at the top
    private void Follow(bool animate)
    {
        if (rows.Children.Count == 0 || ActualHeight <= 0) return;
        if (lines[0].Time == null)
        {
            ScrollTo(ActualHeight * 0.12, animate);
            return;
        }
        var row = (FrameworkElement)rows.Children[Math.Max(0, current)];
        var top = row.TranslatePoint(new Point(), rows).Y;
        ScrollTo(ActualHeight * 0.42 - top - row.ActualHeight / 2, animate);
    }

    private void ScrollTo(double to, bool animate)
    {
        // the first and the last line stop inside the view
        offset = Math.Clamp(to, Math.Min(ActualHeight * 0.42, ActualHeight * 0.6 - rows.ActualHeight), ActualHeight * 0.42);
        var duration = TimeSpan.FromMilliseconds(animate && IsVisible ? ScrollMs : 0);
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}
