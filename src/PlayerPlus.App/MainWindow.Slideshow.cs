using System.Windows.Threading;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Input;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private DispatcherTimer? slideshow;

    internal bool InSlideshow => slideshow?.IsEnabled == true;

    internal void ToggleSlideshow()
    {
        if (InSlideshow)
        {
            StopSlideshow(toast: true);
            return;
        }
        if (state.Mode != ChromeMode.Photo || NextPhoto() == null)
        {
            chrome?.ShowToast("No other photos here");
            return;
        }
        if (slideshow == null)
        {
            slideshow = new DispatcherTimer();
            slideshow.Tick += (_, _) => Slide();
        }
        slideshow.Interval = App.Settings.Current.SlideshowInterval;
        lastStep = 1;
        slideshow.Start();
        chrome?.ShowToast($"Slideshow · {ShortcutExtension.Text(Command.Slideshow)} stops");
    }

    private void StopSlideshow(bool toast = false)
    {
        if (!InSlideshow) return;
        slideshow!.Stop();
        if (toast) chrome?.ShowToast("Slideshow stopped");
    }

    // a step by hand gives the new photo a whole interval
    private void RestartSlideshow()
    {
        if (!InSlideshow) return;
        slideshow!.Stop();
        slideshow.Start();
    }

    private void Slide()
    {
        // a dialog on top holds the show
        if (modal != null) return;
        if (state.Mode != ChromeMode.Photo || !IsVisible || NextPhoto() is not { } next)
        {
            StopSlideshow();
            return;
        }
        ShowFile(next, fromPanel: true);
    }

    // panel order, round to the first after the last
    private string? NextPhoto()
    {
        if (folder is not { Items: { Count: > 0 } items } || currentPath == null) return null;
        var i = folder.IndexOf(currentPath);
        for (var k = 1; k <= items.Count; k++)
        {
            var e = items[((i + k) % items.Count + items.Count) % items.Count];
            if (e.Kind == MediaKind.Photo && !string.Equals(e.Path, currentPath, StringComparison.OrdinalIgnoreCase)) return e.Path;
        }
        return null;
    }
}
