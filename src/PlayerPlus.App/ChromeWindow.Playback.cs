using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using PlayerPlus.App.Views;
using PlayerPlus.Core.Input;
using PlayerPlus.Core.Playback;
using PlayerPlus.Core.Settings;

namespace PlayerPlus.App;

public partial class ChromeWindow
{
    // the slider thumb; its centre never goes past half of it at either end
    private const double ThumbSize = 9;

    // the time runs only while the controls are on screen
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool scrubbing;
    private double scrubTime;
    private bool? shownPaused;
    private IReadOnlyList<MediaChapter>? shownChapters;
    private double shownDuration = -1;
    private double shownMarksWidth = -1;
    private double shownSpeed = 1;

    private MediaView Media => main.MediaHost;

    private void WirePlayback()
    {
        BtnPlay.Click += (_, _) => main.Run(Command.PlayPause);
        BtnBack.Click += (_, _) => main.Run(Command.SeekBack);
        BtnForward.Click += (_, _) => main.Run(Command.SeekForward);
        BtnSpeed.Click += (_, _) => OpenSpeedMenu();
        BtnAutoNext.Click += (_, _) => main.ToggleAutoNext();
        UpdateAutoNext();
        BtnBack.ContextMenuOpening += OnSeekMenu;
        BtnForward.ContextMenuOpening += OnSeekMenu;
        UpdateSeekStep();
        BtnPrev.Click += (_, _) => main.Run(Command.PreviousFile);
        BtnNext.Click += (_, _) => main.Run(Command.NextFile);
        TransportGroup.MouseLeftButtonDown += (_, e) => e.Handled = true;
        BtnMute.Click += (_, _) => main.Run(Command.Mute);
        Media.Changed += UpdateMedia;
        clock.Tick += (_, _) =>
        {
            if (!chromeShown || mode != ChromeMode.Video) clock.Stop();
            else UpdateMedia();
        };

        SeekArea.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (Media.Duration <= 0) return;
            scrubbing = SeekArea.CaptureMouse();
            Scrub(e.GetPosition(SeekArea).X, exact: false);
        };
        SeekArea.MouseMove += (_, e) =>
        {
            var x = e.GetPosition(SeekArea).X;
            if (scrubbing) Scrub(x, exact: false);
            ShowSeekTip(x);
        };
        SeekArea.MouseLeftButtonUp += (_, e) =>
        {
            if (!scrubbing) return;
            Scrub(e.GetPosition(SeekArea).X, exact: true);
            SeekArea.ReleaseMouseCapture();
        };
        SeekArea.LostMouseCapture += (_, _) =>
        {
            scrubbing = false;
            if (!SeekArea.IsMouseOver) SeekTip.Visibility = Visibility.Collapsed;
            UpdateMedia();
        };
        SeekArea.MouseLeave += (_, _) => { if (!scrubbing) SeekTip.Visibility = Visibility.Collapsed; };
        SeekArea.SizeChanged += (_, _) => UpdateChapterMarks();

        VolumeArea.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                main.SetVolume(100);
                return;
            }
            VolumeArea.CaptureMouse();
            DragVolume(e.GetPosition(VolumeBar).X);
        };
        VolumeArea.MouseMove += (_, e) => { if (VolumeArea.IsMouseCaptured) DragVolume(e.GetPosition(VolumeBar).X); };
        VolumeArea.MouseLeftButtonUp += (_, _) => VolumeArea.ReleaseMouseCapture();
        PlayRow.SizeChanged += (_, _) => FitPlayRow();
    }

    // centred needs the wider side's room on both sides of it
    private void FitPlayRow()
    {
        static double Width(Panel panel) => panel.Children.Cast<UIElement>().Sum(c => c.DesiredSize.Width);
        var side = Math.Max(Width(VolumeGroup), Width(RightGroup));
        var centred = PlayRow.ActualWidth >= Width(TransportGroup) + 2 * side;
        var width = centred ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        if (PlayLeft.Width != width) PlayLeft.Width = width;
    }

    private static double Fraction(double x, double width) =>
        width <= ThumbSize ? 0 : Math.Clamp((x - ThumbSize / 2) / (width - ThumbSize), 0, 1);

    private double TimeAt(double x) => Fraction(x, SeekArea.ActualWidth) * Media.Duration;

    private void Scrub(double x, bool exact)
    {
        scrubTime = TimeAt(x);
        Media.Seek(scrubTime, exact);
        UpdateMedia();
    }

    private void DragVolume(double x) => main.SetVolume(Fraction(x, VolumeBar.ActualWidth) * MediaView.MaxVolume);

    private void ShowSeekTip(double x)
    {
        var duration = Media.Duration;
        if (duration <= 0)
        {
            SeekTip.Visibility = Visibility.Collapsed;
            return;
        }
        var time = TimeAt(x);
        var chapter = Media.Chapters.LastOrDefault(c => c.Time <= time)?.Title;
        SeekTipText.Text = string.IsNullOrWhiteSpace(chapter) ? Clock(time, duration) : $"{Clock(time, duration)}  {chapter}";
        SeekTip.Visibility = Visibility.Visible;
        SeekTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = SeekTip.DesiredSize.Width;
        Canvas.SetLeft(SeekTip, Math.Clamp(x - width / 2, -12, Math.Max(-12, SeekArea.ActualWidth + 12 - width)));
    }

    private void UpdateMedia()
    {
        if (mode != ChromeMode.Video) return;
        if (chromeShown) clock.Start();
        var media = Media;
        var duration = media.Duration;
        var position = scrubbing ? scrubTime : media.Position;
        TimeText.Text = Clock(position, duration);
        DurationText.Text = Clock(duration, duration);
        SeekBar.Value = duration > 0 ? Math.Clamp(position / duration, 0, 1) : 0;

        var paused = media.Paused || media.AtEnd;
        if (paused != shownPaused)
        {
            shownPaused = paused;
            BtnPlay.Icon = (Geometry)FindResource(paused ? "Icon.Play" : "Icon.Pause");
            BtnPlay.ToolTip = ShortcutExtension.Text(Command.PlayPause, paused ? "Play" : "Pause");
            // pausing shows the controls, playing again lets them fade
            if (IsVisible) ShowChrome();
        }

        if (!ReferenceEquals(media.Chapters, shownChapters) || duration != shownDuration) UpdateChapterMarks();

        if (media.Speed != shownSpeed)
        {
            shownSpeed = media.Speed;
            BtnSpeed.Content = PlaybackSpeed.Label(shownSpeed);
        }

        var volume = media.Volume;
        VolumeBar.Value = volume;
        VolumeText.Text = $"{volume:0}%";
        if (media.Muted)
        {
            VolumeBar.Foreground = VolumeText.Foreground = (Brush)FindResource("Brush.TextFaint");
        }
        else if (volume > 100)
        {
            VolumeBar.Foreground = VolumeText.Foreground = (Brush)FindResource("Brush.Amber");
        }
        else
        {
            VolumeBar.ClearValue(ForegroundProperty);
            VolumeText.ClearValue(ForegroundProperty);
        }
        var muted = media.Muted || volume == 0;
        BtnMute.Icon = (Geometry)FindResource(muted ? "Icon.VolumeMuted" : "Icon.Volume");
        BtnMute.ToolTip = ShortcutExtension.Text(Command.Mute, media.Muted ? "Unmute" : "Mute");
    }

    private void UpdateChapterMarks()
    {
        var chapters = Media.Chapters;
        var duration = Media.Duration;
        var width = SeekArea.ActualWidth;
        if (ReferenceEquals(chapters, shownChapters) && duration == shownDuration && width == shownMarksWidth) return;
        shownChapters = chapters;
        shownDuration = duration;
        shownMarksWidth = width;
        ChapterMarks.Children.Clear();
        if (duration <= 0 || width <= ThumbSize) return;
        var brush = (Brush)FindResource("Brush.TextOnScrim");
        foreach (var chapter in chapters)
        {
            // the first chapter starts the file, no mark for it
            if (chapter.Time <= 0 || chapter.Time >= duration) continue;
            var mark = new Rectangle { Width = 2, Height = 8, Fill = brush };
            Canvas.SetLeft(mark, ThumbSize / 2 + chapter.Time / duration * (width - ThumbSize) - 1);
            Canvas.SetTop(mark, (SeekArea.ActualHeight - 8) / 2);
            ChapterMarks.Children.Add(mark);
        }
    }

    // hours only when the file is that long, so the time doesn't jump in width
    internal void UpdateSeekStep()
    {
        var step = App.Settings.Current.SeekStep;
        BtnBack.Content = BtnForward.Content = step.ToString();
        // two digits only fit inside the arc a size smaller
        BtnBack.FontSize = BtnForward.FontSize = step < 10 ? 8.5 : 6.5;
        BtnBack.ToolTip = ShortcutExtension.Text(Command.SeekBack, $"Back {step} s");
        BtnForward.ToolTip = ShortcutExtension.Text(Command.SeekForward, $"Forward {step} s");
    }

    // right-click on a ± button picks the step instead of the player menu
    private void OnSeekMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        var step = App.Settings.Current.SeekStep;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Top, MinWidth = 150 };
        menu.Items.Add(new MenuItem { Header = "Seek step", Style = (Style)FindResource("MenuCaption") });
        foreach (var seconds in AppSettings.SeekChoices)
        {
            var item = new MenuItem { Header = $"{seconds} s", IsCheckable = true, IsChecked = seconds == step };
            item.Click += (_, _) => main.SetSeekStep(seconds);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    internal void UpdateAutoNext()
    {
        var on = App.Settings.Current.AutoNext;
        BtnAutoNext.IsActive = on;
        BtnAutoNext.ToolTip = on ? "Play next automatically: on" : "Play next automatically: off";
    }

    private void OpenSpeedMenu()
    {
        var menu = new ContextMenu { PlacementTarget = BtnSpeed, Placement = PlacementMode.Top, MinWidth = 150 };
        menu.Items.Add(new MenuItem { Header = "Speed", Style = (Style)FindResource("MenuCaption") });
        foreach (var speed in PlaybackSpeed.Choices)
        {
            var item = new MenuItem { Header = PlaybackSpeed.Label(speed), IsCheckable = true, IsChecked = Math.Abs(speed - Media.Speed) < 0.001 };
            item.Click += (_, _) => main.SetSpeed(speed);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    internal static string Clock(double seconds, double duration)
    {
        var t = TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Max(0, Math.Floor(seconds)) : 0);
        return duration >= 3600 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";
    }
}
