using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlayerPlus.Core.Folders;

namespace PlayerPlus.App.Panels;

internal sealed class PanelBinder
{
    private readonly ListBox list;
    private readonly double centerItemWidth;
    private bool syncing;

    // centerItemWidth > 0 keeps the current item in the middle of a horizontal strip
    public PanelBinder(ListBox list, double centerItemWidth = 0)
    {
        this.list = list;
        this.centerItemWidth = centerItemWidth;
        list.SelectionChanged += OnSelectionChanged;
    }

    public event Action<FolderEntry>? Activated;

    public string? Current => list.Tag as string;

    public IEnumerable<FolderEntry> Selected => list.SelectedItems.Cast<FolderEntry>();

    public void SetItems(IReadOnlyList<FolderEntry> items)
    {
        if (ReferenceEquals(list.ItemsSource, items)) return;
        var viewer = Viewer();
        var offset = centerItemWidth > 0 ? viewer?.HorizontalOffset ?? 0 : viewer?.VerticalOffset ?? 0;
        var selected = list.SelectedItems.Count > 1
            ? new HashSet<string>(Selected.Select(e => e.Path), StringComparer.OrdinalIgnoreCase)
            : null;

        syncing = true;
        try
        {
            list.ItemsSource = items;
            if (selected != null)
            {
                foreach (var e in items)
                {
                    if (selected.Contains(e.Path)) list.SelectedItems.Add(e);
                }
            }
            else
            {
                SelectCurrent(items);
            }
        }
        finally
        {
            syncing = false;
        }

        if (centerItemWidth > 0) viewer?.ScrollToHorizontalOffset(offset);
        else viewer?.ScrollToVerticalOffset(offset);
        if (centerItemWidth > 0) Center();
    }

    public void SetCurrent(string path)
    {
        list.Tag = path;
        syncing = true;
        try
        {
            SelectCurrent(list.ItemsSource as IReadOnlyList<FolderEntry> ?? []);
        }
        finally
        {
            syncing = false;
        }
        if (centerItemWidth > 0)
            Center();
        else if (list.SelectedItem != null)
            list.ScrollIntoView(list.SelectedItem);
    }

    private void SelectCurrent(IReadOnlyList<FolderEntry> items)
    {
        var current = Current;
        list.SelectedItem = current == null
            ? null
            : items.FirstOrDefault(e => string.Equals(e.Path, current, StringComparison.OrdinalIgnoreCase));
    }

    private void Center()
    {
        list.UpdateLayout();
        if (Viewer() is not { } viewer || list.SelectedIndex < 0) return;
        viewer.ScrollToHorizontalOffset(list.SelectedIndex * centerItemWidth - (viewer.ViewportWidth - centerItemWidth) / 2);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || list.SelectedItems.Count != 1) return;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0) return;
        if (list.SelectedItem is FolderEntry entry) Activated?.Invoke(entry);
    }

    // the PanelList template has the ScrollViewer at its root
    private ScrollViewer? Viewer() =>
        VisualTreeHelper.GetChildrenCount(list) > 0 ? VisualTreeHelper.GetChild(list, 0) as ScrollViewer : null;
}
