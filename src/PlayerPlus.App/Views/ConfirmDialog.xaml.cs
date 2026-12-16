using System.Windows;

namespace PlayerPlus.App.Views;

public partial class ConfirmDialog : Window
{
    private ConfirmDialog()
    {
        InitializeComponent();
        BtnOk.Click += (_, _) => DialogResult = true;
        MouseLeftButtonDown += (_, _) => DragMove();
    }

    public static bool Ask(Window owner, string heading, string detail, string action)
    {
        var dialog = new ConfirmDialog { Owner = owner };
        dialog.Heading.Text = heading;
        dialog.Detail.Text = detail;
        dialog.Detail.Visibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        dialog.BtnOk.Content = action;
        return dialog.ShowDialog() == true;
    }
}
