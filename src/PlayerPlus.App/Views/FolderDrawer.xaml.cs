using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlayerPlus.App.Panels;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;

namespace PlayerPlus.App.Views;

public partial class FolderDrawer : UserControl
{
    public const double DrawerWidth = 300;

    private readonly Window window;
    private FolderModel? model;
    private bool syncingChips;

    internal FolderDrawer(Window window)
    {
        this.window = window;
        InitializeComponent();
        Binder = new PanelBinder(List);

        Header.MouseLeftButtonDown += OnHeaderDown;
        BtnMin.Click += (_, _) => window.WindowState = WindowState.Minimized;
        BtnMax.Click += (_, _) => ToggleMaximize();
        BtnClose.Click += (_, _) => window.Close();
        window.StateChanged += (_, _) => UpdateMaxButton();
        UpdateMaxButton();

        ChipAll.Checked += (_, _) => SetKind(null);
        ChipPhoto.Checked += (_, _) => SetKind(MediaKind.Photo);
        ChipVideo.Checked += (_, _) => SetKind(MediaKind.Video);
        ChipAudio.Checked += (_, _) => SetKind(MediaKind.Audio);

        List.PreviewTextInput += OnTextInput;
        List.PreviewKeyDown += OnListKey;
        BtnClearFilter.Click += (_, _) => SetNameFilter("");
    }

    internal PanelBinder Binder { get; }

    internal void Show(FolderModel folder)
    {
        model = folder;
        FolderName.Text = Path.GetFileName(folder.Folder) is { Length: > 0 } name ? name : folder.Folder;
        FolderPath.Text = Path.GetDirectoryName(folder.Folder) ?? "";
        Refresh();
    }

    internal void Refresh()
    {
        if (model == null) return;
        syncingChips = true;
        (model.Filter switch
        {
            MediaKind.Photo => ChipPhoto,
            MediaKind.Video => ChipVideo,
            MediaKind.Audio => ChipAudio,
            _ => ChipAll,
        }).IsChecked = true;
        syncingChips = false;

        CountText.Text = model.Items.Count.ToString();
        FilterRow.Visibility = model.NameFilter.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FilterText.Text = model.NameFilter;
        Binder.SetItems(model.Items);
    }

    private void SetKind(MediaKind? kind)
    {
        if (!syncingChips && model != null) model.Filter = kind;
    }

    // typing in the list filters it by name
    private void OnTextInput(object sender, TextCompositionEventArgs e)
    {
        if (model == null || e.Text.Length == 0 || char.IsControl(e.Text[0])) return;
        SetNameFilter(model.NameFilter + e.Text);
        e.Handled = true;
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (model == null || model.NameFilter.Length == 0) return;
        if (e.Key == Key.Back)
            SetNameFilter(model.NameFilter[..^1]);
        else if (e.Key == Key.Escape)
            SetNameFilter("");
        else
            return;
        e.Handled = true;
    }

    private void SetNameFilter(string text)
    {
        if (model != null) model.NameFilter = text;
    }

    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            ToggleMaximize();
        else
            window.DragMove();
    }

    private void ToggleMaximize() =>
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void UpdateMaxButton()
    {
        var maximized = window.WindowState == WindowState.Maximized;
        BtnMax.Icon = (Geometry)FindResource(maximized ? "Icon.Restore" : "Icon.Maximize");
        BtnMax.ToolTip = maximized ? "Restore" : "Maximize";
    }
}
