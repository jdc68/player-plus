using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace PlayerPlus.App.Controls;

public class Toast : ContentControl
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(1200) };

    public Toast()
    {
        Opacity = 0;
        IsHitTestVisible = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        };
    }

    public void Show(string text)
    {
        Content = text;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        timer.Stop();
        timer.Start();
    }
}
