using System.Windows;
using PlayerPlus.Core.Formats;

namespace PlayerPlus.App.Views;

public partial class TimeDialog : Window
{
    private readonly double duration;

    internal TimeDialog(double position, double duration)
    {
        this.duration = duration;
        InitializeComponent();
        Detail.Text = $"Now {ChromeWindow.Clock(position, duration)} of {ChromeWindow.Clock(duration, duration)}";
        Input.Text = ChromeWindow.Clock(position, duration);
        Input.TextChanged += (_, _) => ShowHint(error: null);
        BtnGo.Click += (_, _) => Go();
        Loaded += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }

    public double Seconds { get; private set; }

    private void Go()
    {
        if (!TimeInput.TryParse(Input.Text, out var seconds))
        {
            ShowHint("Not a time. Try 1:23, 1:02:03 or 90");
            return;
        }
        if (seconds > duration)
        {
            ShowHint($"The file is {ChromeWindow.Clock(duration, duration)} long");
            return;
        }
        Seconds = seconds;
        DialogResult = true;
    }

    private void ShowHint(string? error)
    {
        Hint.Text = error ?? "Like 1:23, 1:02:03 or 90 for seconds";
        Hint.Foreground = (System.Windows.Media.Brush)FindResource(error == null ? "Brush.TextFaint" : "Brush.Amber");
    }
}
