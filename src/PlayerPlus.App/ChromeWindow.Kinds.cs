using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Input;

namespace PlayerPlus.App;

public partial class ChromeWindow
{
    private string shownKinds = "";

    // one switcher in each bar; a folder of a single kind has nothing to switch
    internal void SetKinds(IReadOnlyList<(MediaKind Kind, int Count)> kinds, MediaKind? current)
    {
        var key = string.Join(",", kinds.Select(k => $"{k.Kind}:{k.Count}")) + "/" + current;
        if (key == shownKinds) return;
        shownKinds = key;
        FillKinds(PhotoKinds, kinds, current);
        FillKinds(VideoKinds, kinds, current);
    }

    private void FillKinds(Panel panel, IReadOnlyList<(MediaKind Kind, int Count)> kinds, MediaKind? current)
    {
        panel.Children.Clear();
        panel.Visibility = kinds.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (kinds.Count < 2) return;
        var faint = (Brush)FindResource("Brush.TextFaint");
        var tip = ShortcutExtension.Text(Command.NextKind, "Switch between photos, videos and music");
        for (var i = 0; i < kinds.Count; i++)
        {
            var (kind, count) = kinds[i];
            var chip = new RadioButton
            {
                Style = (Style)FindResource("Chip"),
                GroupName = panel.Name,
                IsChecked = kind == current,
                ToolTip = tip,
                Content = new TextBlock { Inlines = { new Run(kind.ToString()), new Run($" {count}") { Foreground = faint } } },
            };
            if (i == kinds.Count - 1) chip.Margin = new Thickness(0);
            AutomationProperties.SetAutomationId(chip, $"{panel.Name}.{kind}");
            chip.Checked += (_, _) => main.SwitchKind(kind);
            panel.Children.Add(chip);
        }
    }
}
