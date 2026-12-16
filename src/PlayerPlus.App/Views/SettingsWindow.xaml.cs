using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PlayerPlus.App.Views;

public partial class SettingsWindow : Window
{
    private readonly MainWindow main;
    private bool refreshing;

    internal SettingsWindow(MainWindow main)
    {
        this.main = main;
        InitializeComponent();
        Refresh();
        FilePath.Text = App.Settings.File;
        FilePath.ToolTip = App.Settings.File;

        var s = App.Settings.Current;
        Bind(KeepRunning, on => Change(() => s.KeepRunning = on));
        Bind(ShowPanel, on => Change(() => s.ShowPanel = on));
        Bind(IncludeSubfolders, on => Change(() => s.IncludeSubfolders = on));
        Bind(StartWithWindows, SetAutostart);
        BtnShowFile.Click += (_, _) => ShowFile();
        BtnClose.Click += (_, _) => Close();
        Header.MouseLeftButtonDown += (_, _) => DragMove();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Close();
            e.Handled = true;
        };
    }

    internal void Refresh()
    {
        refreshing = true;
        var s = App.Settings.Current;
        KeepRunning.IsChecked = s.KeepRunning;
        ShowPanel.IsChecked = s.ShowPanel;
        IncludeSubfolders.IsChecked = s.IncludeSubfolders;
        StartWithWindows.IsChecked = Autostart.IsOn;
        refreshing = false;
    }

    // Checked/Unchecked, not Click: keyboard and UI Automation toggle without a click
    private void Bind(CheckBox box, Action<bool> set)
    {
        box.Checked += (_, _) => { if (!refreshing) set(true); };
        box.Unchecked += (_, _) => { if (!refreshing) set(false); };
    }

    private void Change(Action apply)
    {
        apply();
        main.ApplySettings();
    }

    private void SetAutostart(bool on)
    {
        try
        {
            Autostart.Set(on);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or SecurityException)
        {
            // policy may lock the Run key
        }
        Refresh();
    }

    // the file appears with the first change, so write the defaults out first
    private void ShowFile()
    {
        if (!File.Exists(App.Settings.File) && !main.SaveSettings()) return;
        FileActions.ShowInFolder([App.Settings.File]);
    }
}
