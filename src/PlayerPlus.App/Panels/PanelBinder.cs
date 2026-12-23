using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PlayerPlus.Core.Folders;

namespace PlayerPlus.App.Panels;

internal sealed class PanelBinder
{
    private const double SlideMs = 160;

    private readonly ListBox list;
    private readonly double centerItemWidth;
    private readonly Func<bool> canSlide;
    private bool syncing;
    private bool sliding;
    private double slideFrom, slideTo;
    private long slideStarted;

    // centerItemWidth > 0 keeps the current item in the middle of a horizontal strip; canSlide says the strip is in sight
    public PanelBinder(ListBox list, double centerItemWidth = 0, Func<bool>? canSlide = null)
    {
        this.list = list;
        this.centerItemWidth = centerItemWidth;
        this.canSlide = canSlide ?? (() => false);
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
        if (centerItemWidth > 0) Center(slide: false);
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
            Center(slide: true);
        else if (list.SelectedItem != null)
            list.ScrollIntoView(list.SelectedItem);
    }

    // the current file stays selected among them
    public void Select(IReadOnlySet<string> chosen)
    {
        syncing = true;
        try
        {
            foreach (var e in list.ItemsSource as IReadOnlyList<FolderEntry> ?? [])
            {
                if (chosen.Contains(e.Path) && !list.SelectedItems.Contains(e)) list.SelectedItems.Add(e);
            }
        }
        finally
        {
            syncing = false;
        }
    }

    private void SelectCurrent(IReadOnlyList<FolderEntry> items)
    {
        var current = Current;
        list.SelectedItem = current == null
            ? null
            : items.FirstOrDefault(e => string.Equals(e.Path, current, StringComparison.OrdinalIgnoreCase));
    }

    // the strip got a new width: unfolded from zero height or the window resized
    public void Recenter()
    {
        if (centerItemWidth > 0) Center(slide: false);
    }

    public void StopSlide()
    {
        if (!sliding) return;
        sliding = false;
        CompositionTarget.Rendering -= OnSlideFrame;
    }

    private void Center(bool slide)
    {
        list.UpdateLayout();
        if (Viewer() is not { } viewer || list.SelectedIndex < 0) return;
        var target = list.SelectedIndex * centerItemWidth - (viewer.ViewportWidth - centerItemWidth) / 2;
        target = Math.Clamp(target, 0, Math.Max(0, viewer.ExtentWidth - viewer.ViewportWidth));
        var from = viewer.HorizontalOffset;
        // a far jump or a strip nobody sees just lands
        if (!slide || !canSlide() || Math.Abs(target - from) < 1 || Math.Abs(target - from) > viewer.ViewportWidth)
        {
            StopSlide();
            viewer.ScrollToHorizontalOffset(target);
            return;
        }
        // a slide on its way goes on from where it is
        slideFrom = from;
        slideTo = target;
        slideStarted = Stopwatch.GetTimestamp();
        if (sliding) return;
        sliding = true;
        CompositionTarget.Rendering += OnSlideFrame;
    }

    private void OnSlideFrame(object? sender, EventArgs e)
    {
        if (Viewer() is not { } viewer)
        {
            StopSlide();
            return;
        }
        var t = Math.Min(1, Stopwatch.GetElapsedTime(slideStarted).TotalMilliseconds / SlideMs);
        var eased = 1 - Math.Pow(1 - t, 3);
        viewer.ScrollToHorizontalOffset(slideFrom + (slideTo - slideFrom) * eased);
        if (t >= 1) StopSlide();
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
