using System.Windows;
using System.Windows.Input;

namespace PlayerPlus.App.Views;

public partial class ConfirmDialog : Window
{
    private Key okKey, otherKey;

    private ConfirmDialog()
    {
        InitializeComponent();
        BtnOk.Click += (_, _) => DialogResult = true;
        BtnOther.Click += (_, _) => Choose(other: true);
    }

    public bool ChoseOther { get; private set; }

    public static ConfirmDialog Create(string heading, string detail, string action)
    {
        var dialog = new ConfirmDialog();
        dialog.Heading.Text = heading;
        dialog.Detail.Text = detail;
        dialog.Detail.Visibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        dialog.BtnOk.Content = action;
        return dialog;
    }

    // two answers, each with a letter key; Enter is the first
    public static ConfirmDialog Create(string heading, string detail, (string Text, Key Key) action, (string Text, Key Key) other)
    {
        var dialog = Create(heading, detail, action.Text);
        dialog.okKey = action.Key;
        dialog.otherKey = other.Key;
        dialog.BtnOther.Content = other.Text;
        dialog.BtnOther.Visibility = Visibility.Visible;
        dialog.BtnOk.ToolTip = $"{action.Key} or Enter";
        dialog.BtnOther.ToolTip = other.Key.ToString();
        dialog.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (e.Key == dialog.okKey) dialog.Choose(other: false);
            else if (e.Key == dialog.otherKey) dialog.Choose(other: true);
            else return;
            e.Handled = true;
        };
        return dialog;
    }

    public void Note(string text)
    {
        NoteText.Text = text;
        NoteText.Visibility = Visibility.Visible;
    }

    private void Choose(bool other)
    {
        ChoseOther = other;
        DialogResult = true;
    }
}
