using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PlayerPlus.Core.Input;
using PlayerPlus.Core.Playback;
using PlayerPlus.App.Views;

namespace PlayerPlus.App;

public partial class ChromeWindow
{
    // a maximized song window keeps the card this wide
    private const double AudioColumnMax = 520;
    private const double AudioSide = 22;
    private const double AudioBarBottom = 16;
    private const double SmallCover = 72;
    // under the window buttons
    private const double AudioTop = 44;

    private bool audioLayout;
    private bool trackList;
    private double audioListTop;

    private void WireAudio()
    {
        BtnShuffle.Click += (_, _) => main.ToggleShuffle();
        BtnRepeat.Click += (_, _) => main.CycleRepeat();
        Root.SizeChanged += (_, _) => LayoutAudio();
        VideoBar.SizeChanged += (_, _) => LayoutAudio();
        UpdateAudioButtons();
    }

    // the song window: the cover and tags on top, a bar without the video's buttons, never fading
    internal void SetAudio(bool on)
    {
        if (on == audioLayout) return;
        audioLayout = on;
        AudioCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        var video = on ? Visibility.Collapsed : Visibility.Visible;
        foreach (var element in new UIElement[] { BtnBack, BtnForward, BtnSpeed, BtnSubtitles, BtnAudioTrack, BtnFullscreenVideo, VolumeText, TitleBlock, BtnPin, BtnMax })
            element.Visibility = video;
        BtnShuffle.Visibility = BtnRepeat.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        VolumeArea.Width = on ? 56 : 92;
        BottomScrim.Visibility = on || mode == ChromeMode.Empty ? Visibility.Hidden : Visibility.Visible;
        BtnPanelVideo.ToolTip = ShortcutExtension.Text(Command.TogglePanel, on ? "Track list" : "Folder panel");
        if (!on)
        {
            VideoBar.ClearValue(WidthProperty);
            VideoBar.HorizontalAlignment = HorizontalAlignment.Stretch;
            VideoBar.Margin = new Thickness(24, 0, 24, 14);
        }
        LayoutAudio();
        PlaceDrawer();
        ShowChrome();
    }

    internal void ShowSong(AudioTags tags)
    {
        SongTitle.Text = tags.Title;
        SongTitle.ToolTip = tags.Title;
        SongArtist.Text = tags.Artist ?? "";
        SongArtist.Visibility = tags.Artist == null ? Visibility.Collapsed : Visibility.Visible;
        SongDetails.Text = tags.Details;
        SongDetails.Visibility = tags.Details.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        LayoutAudio();
    }

    internal void ShowCover(ImageSource? cover)
    {
        CoverImage.Source = cover;
        CoverNote.Visibility = cover == null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void UpdateAudioButtons()
    {
        var s = App.Settings.Current;
        BtnShuffle.IsActive = s.Shuffle;
        BtnShuffle.ToolTip = s.Shuffle ? "Shuffle: on" : "Shuffle: off";
        BtnRepeat.IsActive = s.Repeat != RepeatMode.Off;
        BtnRepeat.Icon = (Geometry)FindResource(s.Repeat == RepeatMode.One ? "Icon.RepeatOne" : "Icon.Repeat");
        BtnRepeat.ToolTip = s.Repeat switch
        {
            RepeatMode.All => "Repeat: the folder",
            RepeatMode.One => "Repeat: this song",
            _ => "Repeat: off",
        };
    }

    // a big cover over the text, or a small one beside it with the track list below
    private void LayoutAudio()
    {
        if (!audioLayout) return;
        double width = Root.ActualWidth, height = Root.ActualHeight;
        if (width <= 0 || height <= 0) return;
        var column = Math.Min(width, AudioColumnMax);
        var inner = column - 2 * AudioSide;
        if (VideoBar.HorizontalAlignment != HorizontalAlignment.Center) VideoBar.HorizontalAlignment = HorizontalAlignment.Center;
        if (VideoBar.Width != inner) VideoBar.Width = inner;
        var bar = VideoBar.ActualHeight > 0 ? VideoBar.ActualHeight : 60;
        AudioColumn.Width = column;
        if (trackList)
        {
            Grid.SetRow(SongText, 0);
            Grid.SetColumn(SongText, 1);
            Grid.SetColumnSpan(SongText, 1);
            SongText.Margin = new Thickness(16, AudioTop, AudioSide, 0);
            SongTitle.FontSize = 16;
            SongTitle.LineHeight = 21;
            SongTitle.MaxHeight = 21;
            CoverBox.Width = CoverBox.Height = SmallCover;
            CoverBox.Margin = new Thickness(AudioSide, AudioTop, 0, 0);
            AudioColumn.Margin = new Thickness();
            SetBarBottom(AudioBarBottom);
            audioListTop = AudioTop + SmallCover + 16;
        }
        else
        {
            Grid.SetRow(SongText, 1);
            Grid.SetColumn(SongText, 0);
            Grid.SetColumnSpan(SongText, 2);
            SongText.Margin = new Thickness(AudioSide, 18, AudioSide, 0);
            SongTitle.FontSize = 20;
            SongTitle.LineHeight = 26;
            SongTitle.MaxHeight = 52;
            SongText.Measure(new Size(column, double.PositiveInfinity));
            var text = SongText.DesiredSize.Height;
            const double gap = 22;
            var cover = Math.Max(0, Math.Min(column, height - text - gap - bar - AudioBarBottom));
            CoverBox.Margin = new Thickness();
            CoverBox.Width = column;
            CoverBox.Height = cover;
            // much room to spare, as when maximized: the card and its bar sit in the middle; a little stays above the bar
            var spare = Math.Max(0, height - (cover + text + gap + bar + AudioBarBottom));
            var top = spare > 60 ? spare / 2 : 0;
            AudioColumn.Margin = new Thickness(0, top, 0, 0);
            SetBarBottom(AudioBarBottom + (top > 0 ? spare - top : 0));
        }
        PlaceDrawer();
    }

    private void SetBarBottom(double bottom)
    {
        var margin = new Thickness(0, 0, 0, bottom);
        if (VideoBar.Margin != margin) VideoBar.Margin = margin;
    }

    // the track list fills the card between the song and the bar
    private Thickness AudioDrawerMargin()
    {
        var side = Math.Max(12, (Root.ActualWidth - Math.Min(Root.ActualWidth, AudioColumnMax)) / 2 + 12);
        return new Thickness(side, audioListTop, side, VideoBar.ActualHeight + VideoBar.Margin.Bottom + 12);
    }
}
