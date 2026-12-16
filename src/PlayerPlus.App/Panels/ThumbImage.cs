using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PlayerPlus.App.Panels;

public sealed class ThumbImage : Image
{
    public static readonly DependencyProperty PathProperty = DependencyProperty.Register(
        nameof(Path), typeof(string), typeof(ThumbImage), new PropertyMetadata(null, (d, _) => ((ThumbImage)d).Reload()));

    private ThumbnailLoader.Request? request;

    public ThumbImage()
    {
        Stretch = Stretch.UniformToFill;
        Loaded += (_, _) => Reload();
        Unloaded += (_, _) => Cancel();
    }

    public string? Path
    {
        get => (string?)GetValue(PathProperty);
        set => SetValue(PathProperty, value);
    }

    private void Reload()
    {
        Cancel();
        Source = null;
        if (Path is not { } path || !IsLoaded) return;
        var size = PixelSize();
        if (ThumbnailLoader.Cached(path, size) is { } cached)
        {
            Source = cached;
            return;
        }
        request = ThumbnailLoader.Load(path, size, image => Source = image);
    }

    private void Cancel()
    {
        if (request != null) request.Cancelled = true;
        request = null;
    }

    // the shell keeps 96 and 256 px; ask for one of those
    private int PixelSize()
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return Math.Max(Width, Height) * scale <= 96 ? 96 : 256;
    }
}
