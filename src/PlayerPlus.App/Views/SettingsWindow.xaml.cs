using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PlayerPlus.Core.Settings;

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
        Bind(AbLoop, on => Change(() => s.AbLoop = on));
        Bind(AspectRatio, on => Change(() => s.AspectRatio = on));
        PhotoCache.Click += (_, _) => Choose(PhotoCache, AppSettings.PhotoCacheChoices, s.PhotoCacheMb, mb => $"{mb} MB", mb => s.PhotoCacheMb = mb);
        Slideshow.Click += (_, _) => Choose(Slideshow, AppSettings.SlideshowChoices, s.SlideshowSeconds, Seconds, n => s.SlideshowSeconds = n);
        SeekStep.Click += (_, _) => Choose(SeekStep, AppSettings.SeekChoices, s.SeekStep, Seconds, n => s.SeekSeconds = n);
        BtnShowFile.Click += (_, _) => ShowFile();
        DefaultApp.Click += (_, _) => SetDefault();
        BtnClose.Click += (_, _) => Close();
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
        AbLoop.IsChecked = s.AbLoop;
        AspectRatio.IsChecked = s.AspectRatio;
        StartWithWindows.IsChecked = Autostart.IsOn;
        PhotoCacheValue.Text = $"{s.PhotoCacheMb} MB";
        SlideshowValue.Text = Seconds(s.SlideshowSeconds);
        SeekStepValue.Text = Seconds(s.SeekStep);
        refreshing = false;
    }

    private static string Seconds(int n) => n == 1 ? "1 second" : $"{n} seconds";

    private void Choose(Button row, int[] choices, int current, Func<int, string> label, Action<int> set)
    {
        var menu = new ContextMenu { PlacementTarget = row, Placement = PlacementMode.Bottom };
        foreach (var choice in choices)
        {
            var item = new MenuItem { Header = label(choice), IsCheckable = true, IsChecked = choice == current };
            item.Click += (_, _) =>
            {
                Change(() => set(choice));
                Refresh();
            };
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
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

    private static void SetDefault()
    {
        try
        {
            Setup.OpenDefaultApps();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or SecurityException)
        {
            // policy may lock the classes key
        }
    }

    // the file appears with the first change, so write the defaults out first
    private void ShowFile()
    {
        if (!File.Exists(App.Settings.File) && !main.SaveSettings()) return;
        FileActions.ShowInFolder([App.Settings.File]);
    }
}
