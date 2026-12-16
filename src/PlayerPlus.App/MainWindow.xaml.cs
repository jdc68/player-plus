using System.IO;
using System.Windows;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    internal void Open(OpenRequest request)
    {
        var files = request.Files;
        if (files.Count > 0)
        {
            Title = $"{Path.GetFileName(files[0])} — Player+";
            Placeholder.Text = string.Join(Environment.NewLine, files);
        }

        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        Activate();
    }
}
