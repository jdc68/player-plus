using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using PlayerPlus.App.Views;
using PlayerPlus.Core.Input;
using PlayerPlus.Core.Playback;
using PlayerPlus.Core.Settings;
using PlayerPlus.Imaging;
using PlayerPlus.Media;

namespace PlayerPlus.App;

public partial class ChromeWindow
{
    // the slider thumb; its centre never goes past half of it at either end
    private const double ThumbSize = 9;

    private const double SeekFrameWidth = 192;
    private const double SeekFrameHeight = 132;
    // a lower window has no room for the frame
    private const double SeekFrameMinWindow = 320;
    private string? seekFramePath;
    private double seekFrameTime = -1;

    // the time runs only while the controls are on screen
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool scrubbing;
    private bool scrubMoved;
    private double scrubFrom;
    private double scrubTime;
    private bool? shownPaused;
    private IReadOnlyList<MediaChapter>? shownChapters;
    private double shownDuration = -1;
    private double shownMarksWidth = -1;
    private double shownSpeed = 1;
    private bool? volumeFolded;
    private const double VolumeFoldMs = 140;

    private MediaView Media => main.MediaHost;

    private void WirePlayback()
    {
        BtnPlay.Click += (_, _) => main.Run(Command.PlayPause);
        BtnBack.Click += (_, _) => main.Run(Command.SeekBack);
        BtnForward.Click += (_, _) => main.Run(Command.SeekForward);
        BtnSpeed.Click += (_, _) => OpenSpeedMenu();
        BtnSubtitles.Click += (_, _) => OpenSubtitleMenu();
        BtnAudioTrack.Click += (_, _) => OpenAudioMenu();
        BtnVideoZoom.Click += (_, _) => OpenZoomMenu();
        BtnLeavePip.Click += (_, _) => main.TogglePip();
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
        Media.PreviewReady += ShowSeekFrame;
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
            scrubMoved = false;
            scrubFrom = e.GetPosition(SeekArea).X;
            // a click seeks once and exactly: a second seek near the end could land in the next queued song
            Scrub(scrubFrom, exact: true);
        };
        SeekArea.MouseMove += (_, e) =>
        {
            var x = e.GetPosition(SeekArea).X;
            if (scrubbing && (scrubMoved || Math.Abs(x - scrubFrom) >= 1))
            {
                scrubMoved = true;
                Scrub(x, exact: false);
            }
            ShowSeekTip(x);
        };
        SeekArea.MouseLeftButtonUp += (_, e) =>
        {
            if (!scrubbing) return;
            if (scrubMoved) Scrub(e.GetPosition(SeekArea).X, exact: true);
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
        // the wheel over the slider is still the volume
        VolumeGroup.MouseWheel += (_, e) =>
        {
            main.Run(e.Delta > 0 ? Command.VolumeUp : Command.VolumeDown);
            e.Handled = true;
        };
        VolumeText.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) main.SetVolume(100);
            e.Handled = true;
        };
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
        AskSeekFrame(time);
        SeekTip.Visibility = Visibility.Visible;
        SeekTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = SeekTip.DesiredSize.Width;
        var bar = SeekArea.TranslatePoint(new Point(), SeekTipLayer);
        Canvas.SetLeft(SeekTip, bar.X + Math.Clamp(x - width / 2, -12, Math.Max(-12, SeekArea.ActualWidth + 12 - width)));
        Canvas.SetBottom(SeekTip, SeekTipLayer.ActualHeight - bar.Y + 5);
    }

    private void AskSeekFrame(double time)
    {
        var size = audioLayout || pipLayout || ActualHeight < SeekFrameMinWindow ? null : Media.ShownSize();
        SeekFrame.Visibility = size == null ? Visibility.Collapsed : Visibility.Visible;
        if (size is not { } shown) return;
        var scale = Math.Min(SeekFrameWidth / shown.Width, SeekFrameHeight / shown.Height);
        SeekFrame.Width = Math.Max(1, shown.Width * scale);
        SeekFrame.Height = Math.Max(1, shown.Height * scale);
        if (seekFramePath != Media.Path)
        {
            seekFramePath = Media.Path;
            seekFrameTime = -1;
            SeekFrameImage.Source = null;
        }
        if (Math.Abs(time - seekFrameTime) < 0.1) return;
        seekFrameTime = time;
        Media.Preview(time);
    }

    private void ShowSeekFrame(MpvImage frame)
    {
        var picture = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Pixels, frame.Stride);
        SeekFrameImage.Source = Media.Rotation == 0 ? picture : new TransformedBitmap(picture, new RotateTransform(Media.Rotation));
    }

    private void UpdateMedia()
    {
        if (mode != ChromeMode.Video) return;
        if (chromeShown) clock.Start();
        var media = Media;
        var duration = media.Duration;
        // the last frame starts a little before the end, and an MP3 without a header guesses its length long
        var position = scrubbing ? scrubTime : media.AtEnd && duration > 0 ? duration : media.Position;
        TimeText.Text = Clock(position, duration);
        DurationText.Text = Clock(duration, duration);
        if (LyricsPane.IsVisible) LyricsPane.Update(position);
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
        BtnSubtitles.IsActive = media.Subtitle != null;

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
        FoldVolume(media.Muted);
        var muted = media.Muted || volume == 0;
        BtnMute.Icon = (Geometry)FindResource(muted ? "Icon.VolumeMuted" : "Icon.Volume");
        BtnMute.ToolTip = ShortcutExtension.Text(Command.Mute, media.Muted ? "Unmute" : "Mute");
    }

    // muted, the slider and its number fold away behind the speaker; unmuted, they come back with the volume they had
    private void FoldVolume(bool fold)
    {
        if (fold == volumeFolded) return;
        var animate = volumeFolded != null && IsVisible;
        volumeFolded = fold;
        VolumeFold.IsHitTestVisible = !fold;
        var area = VolumeArea.Width + VolumeArea.Margin.Left + VolumeArea.Margin.Right;
        var full = area + (VolumeText.Visibility == Visibility.Visible ? VolumeText.Width : 0);
        // not ActualWidth: a folded panel keeps its children's width there and is only clipped
        var duration = TimeSpan.FromMilliseconds(animate ? VolumeFoldMs : 0);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var width = new DoubleAnimation(double.IsNaN(VolumeFold.Width) ? full : VolumeFold.Width, fold ? 0 : full, duration) { EasingFunction = ease };
        // open again, the width follows the layout once more, as in the mini player
        width.Completed += (_, _) => { if (volumeFolded == false) { VolumeFold.BeginAnimation(WidthProperty, null); VolumeFold.Width = double.NaN; } };
        VolumeFold.BeginAnimation(WidthProperty, width);
        VolumeFold.BeginAnimation(OpacityProperty, new DoubleAnimation(fold ? 0 : 1, duration) { EasingFunction = ease });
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
        OpenMenu(menu);
    }

    internal void UpdateAutoNext()
    {
        var on = audioLayout ? App.Settings.Current.SongAutoNext : App.Settings.Current.AutoNext;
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
        OpenMenu(menu);
    }

    // the mini player keeps the picture, the transport, the slider and full screen
    internal void SetPip(bool on)
    {
        pipLayout = on;
        UpdateBarButtons();
    }

    internal void UpdateVideoZoom(VideoView view, bool map)
    {
        var zoomed = view.IsValid && !view.IsFit;
        BtnVideoZoom.Visibility = zoomed ? Visibility.Visible : Visibility.Collapsed;
        if (zoomed) VideoZoomText.Text = view.IsFill ? "Fill" : $"{view.Scale * 100:0}%";
        ZoomMap.UpdateFrame(new Viewport(view.FrameWidth, view.FrameHeight, view.ViewWidth, view.ViewHeight, 1, view.Scale, view.X, view.Y), map && zoomed);
    }

    private void OpenZoomMenu()
    {
        var menu = new ContextMenu { PlacementTarget = BtnVideoZoom, Placement = PlacementMode.Top, MinWidth = 150 };
        menu.Items.Add(new MenuItem { Header = "Zoom", Style = (Style)FindResource("MenuCaption") });
        void Add(string header, string? gesture, Action act)
        {
            var item = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        Add("Fit (reset)", ShortcutExtension.Text(Command.ZoomFit), () => main.Run(Command.ZoomFit));
        Add(App.Settings.Current.VideoFill ? "Fit to window" : "Fill the window", ShortcutExtension.Text(Command.FitFill), () => main.Run(Command.FitFill));
        Add("100%", ShortcutExtension.Text(Command.Zoom100), () => main.ZoomVideoTo(1));
        Add("200%", null, () => main.ZoomVideoTo(2));
        Add("400%", null, () => main.ZoomVideoTo(4));
        OpenMenu(menu);
    }

    private void FillAspectMenu()
    {
        MenuAspect.Items.Clear();
        foreach (var aspect in VideoShape.Aspects)
        {
            var item = new MenuItem { Header = VideoShape.AspectLabel(aspect), IsCheckable = true, IsChecked = aspect == Media.Aspect };
            item.Click += (_, _) => main.SetAspect(aspect);
            MenuAspect.Items.Add(item);
        }
    }

    // the controls stay while a menu from them is open
    private int openMenus;

    private void OpenMenu(ContextMenu menu)
    {
        openMenus++;
        menu.Closed += (_, _) =>
        {
            openMenus--;
            ShowChrome();
        };
        menu.IsOpen = true;
    }

    // subtitles go above the controls while they are shown
    private void LiftSubtitles()
    {
        var shown = chromeShown && mode == ChromeMode.Video && ActualHeight > 0;
        Media.LiftSubtitles(shown ? (VideoBar.ActualHeight + VideoBar.Margin.Bottom) / ActualHeight : 0);
    }

    private void OpenSubtitleMenu()
    {
        var menu = new ContextMenu { PlacementTarget = BtnSubtitles, Placement = PlacementMode.Top, MinWidth = 200 };
        menu.Items.Add(new MenuItem { Header = "Subtitles", Style = (Style)FindResource("MenuCaption") });
        var off = new MenuItem { Header = "Off", IsCheckable = true, IsChecked = Media.Subtitle == null };
        off.Click += (_, _) => main.SetSubtitle(null, remember: false);
        menu.Items.Add(off);
        foreach (var track in Media.Tracks.Where(t => t.Kind == TrackKind.Subtitle))
        {
            var item = new MenuItem { Header = track.Label, IsCheckable = true, IsChecked = track.Selected };
            item.Click += (_, _) => main.SetSubtitle(track, remember: true);
            menu.Items.Add(item);
        }
        var add = new MenuItem { Header = "Add subtitle file…" };
        add.Click += (_, _) => main.PickSubtitleFile();
        menu.Items.Add(add);

        menu.Items.Add(new Separator());
        var delay = new MenuItem { Style = (Style)FindResource("MenuCaption") };
        var size = new MenuItem { Style = (Style)FindResource("MenuCaption") };
        void Show()
        {
            delay.Header = $"Delay {Media.SubtitleDelay:+0.0;-0.0;0.0} s";
            size.Header = $"Size {Media.SubtitleScale * 100:0}%";
        }
        void Add(string header, Action act)
        {
            var item = new MenuItem { Header = header, StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                act();
                Show();
            };
            menu.Items.Add(item);
        }
        Show();
        menu.Items.Add(delay);
        Add("Earlier by 0.1 s", () => Media.ShiftSubtitles(-0.1));
        Add("Later by 0.1 s", () => Media.ShiftSubtitles(0.1));
        menu.Items.Add(size);
        Add("Smaller", () => Media.ScaleSubtitles(1 / 1.1));
        Add("Bigger", () => Media.ScaleSubtitles(1.1));
        Add("Reset delay and size", Media.ResetSubtitles);
        OpenMenu(menu);
    }

    private void OpenAudioMenu()
    {
        var menu = new ContextMenu { PlacementTarget = BtnAudioTrack, Placement = PlacementMode.Top, MinWidth = 200 };
        menu.Items.Add(new MenuItem { Header = "Audio track", Style = (Style)FindResource("MenuCaption") });
        var audio = Media.Tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        if (audio.Count == 0) menu.Items.Add(new MenuItem { Header = "No audio", IsEnabled = false });
        for (var i = 0; i < audio.Count; i++)
        {
            var track = audio[i];
            var place = i + 1;
            var item = new MenuItem { Header = track.Label, IsCheckable = true, IsChecked = track.Selected };
            item.Click += (_, _) => main.SetAudio(track, place, audio.Count);
            menu.Items.Add(item);
        }
        OpenMenu(menu);
    }

    internal static string Clock(double seconds, double duration)
    {
        var t = TimeSpan.FromSeconds(double.IsFinite(seconds) ? Math.Max(0, Math.Floor(seconds)) : 0);
        return duration >= 3600 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{(int)t.TotalMinutes}:{t:ss}";
    }
}
