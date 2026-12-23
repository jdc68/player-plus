using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PlayerPlus.Core.Input;
using PlayerPlus.Core.Playback;
using PlayerPlus.App.Views;

namespace PlayerPlus.App;

public partial class ChromeWindow
{
    // scaled to the height, the text under it still fits
    private const double CoverMax = 640;
    private const double CoverGap = 28;
    private const double SongTextMin = 420;
    private const double AudioSide = 32;
    private const double MiniCover = 64;
    private const double MiniSide = 16;
    // under the window buttons
    private const double MiniTop = 40;

    // room for the cover and the words side by side
    private const double LyricsBeside = 720;
    private const double LyricsGap = 40;

    private bool hasLyrics;
    private bool audioLayout;
    private bool miniLayout;
    private bool pipLayout;
    private bool previewLayout;
    private static readonly Thickness BarMargin = new(24, 0, 24, 14);

    private void WireAudio()
    {
        BtnShuffle.Click += (_, _) => main.ToggleShuffle();
        BtnRepeat.Click += (_, _) => main.CycleRepeat();
        BtnMini.Click += (_, _) => main.ToggleMiniPlayer();
        BtnLyrics.Click += (_, _) => main.ToggleLyrics();
        LyricsPane.Picked += time =>
        {
            Media.Seek(time);
            LyricsPane.Update(time);
        };
        Root.SizeChanged += (_, _) => LayoutAudio();
        VideoBar.SizeChanged += (_, _) => LayoutAudio();
        UpdateAudioButtons();
    }

    // a song: the card instead of the picture, a bar without the video's buttons, never fading
    internal void SetAudio(bool on)
    {
        if (on == audioLayout) return;
        audioLayout = on;
        if (!on) miniLayout = false;
        AudioCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        BottomScrim.Visibility = on || mode == ChromeMode.Empty ? Visibility.Hidden : Visibility.Visible;
        UpdateBarButtons();
        LayoutAudio();
        PlaceDrawer();
        ShowChrome();
    }

    // the mini player: a small cover, the title, the seek bar and the transport
    internal void SetMini(bool on)
    {
        if (on == miniLayout) return;
        miniLayout = on && audioLayout;
        UpdateBarButtons();
        LayoutAudio();
        UpdateClip();
    }

    // a look from Explorer+: the picture, the title and the seek bar
    internal void SetPreview(bool on)
    {
        previewLayout = on;
        var shown = on ? Visibility.Collapsed : Visibility.Visible;
        BtnPin.Visibility = BtnMin.Visibility = BtnMax.Visibility = PhotoActions.Visibility = PhotoTools.Visibility = shown;
        Root.ContextMenu = on ? null : Menu;
        UpdateBarButtons();
        LayoutAudio();
    }

    private void UpdateBarButtons()
    {
        static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        var song = audioLayout;
        var small = pipLayout || miniLayout || previewLayout;
        BtnBack.Visibility = BtnForward.Visibility = Shown(!song);
        BtnSpeed.Visibility = BtnSubtitles.Visibility = BtnAudioTrack.Visibility = Shown(!song && !small);
        BtnAutoNext.Visibility = Shown(!small);
        BtnLyrics.Visibility = Shown(song && !small && hasLyrics);
        UpdateAutoNext();
        BtnShuffle.Visibility = BtnRepeat.Visibility = Shown(song && !small);
        BtnPanelVideo.Visibility = Shown(!small);
        BtnMini.Visibility = Shown(song && !previewLayout);
        BtnFullscreenVideo.Visibility = Shown(!miniLayout && !previewLayout);
        VolumeText.Visibility = Shown(!small);
        TitleBlock.Visibility = Shown(!pipLayout && !miniLayout);
        BtnLeavePip.Visibility = Shown(pipLayout);
        UpdateInfoButton();
        VolumeArea.Width = miniLayout ? 56 : 92;
        BtnMini.Icon = (Geometry)FindResource(miniLayout ? "Icon.LeavePip" : "Icon.MiniPlayer");
        BtnMini.ToolTip = ShortcutExtension.Text(Command.PictureInPicture, miniLayout ? "Back to the full player" : "Mini player");
        var margin = miniLayout ? new Thickness(MiniSide, 0, MiniSide, 12) : BarMargin;
        if (VideoBar.Margin != margin) VideoBar.Margin = margin;
    }

    internal void ShowLyrics(IReadOnlyList<LyricLine> lines)
    {
        hasLyrics = lines.Count > 0;
        UpdateBarButtons();
        UpdateLyrics();
        LyricsPane.Show(lines);
    }

    internal void UpdateLyrics()
    {
        BtnLyrics.IsActive = App.Settings.Current.ShowLyrics;
        LayoutAudio();
        UpdateMedia();
    }

    internal void ShowSong(AudioTags tags)
    {
        SongTitle.Text = tags.Title;
        SongTitle.ToolTip = tags.Title;
        SongArtist.Text = tags.Artist ?? "";
        SongArtist.Visibility = tags.Artist == null ? Visibility.Collapsed : Visibility.Visible;
        SongDetails.Text = tags.Details;
        LayoutAudio();
    }

    // no cover: a quiet gradient in a colour of its own for each folder, with a note
    internal void ShowCover(ImageSource? cover, string? folder)
    {
        CoverImage.Source = cover;
        CoverBlank.Visibility = cover == null ? Visibility.Visible : Visibility.Collapsed;
        if (cover == null) CoverBlank.Background = BlankCover(folder ?? "");
    }

    private static Brush BlankCover(string seed)
    {
        // FNV-1a: string hashes change between runs
        var hash = 2166136261u;
        foreach (var c in seed.ToUpperInvariant()) hash = (hash ^ c) * 16777619u;
        var hue = hash % 360;
        var brush = new LinearGradientBrush(Hsl(hue, 0.30, 0.30), Hsl((hue + 40) % 360, 0.34, 0.13), new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    private static Color Hsl(double hue, double saturation, double lightness)
    {
        var chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        var x = chroma * (1 - Math.Abs(hue / 60 % 2 - 1));
        var m = lightness - chroma / 2;
        var (r, g, b) = (int)(hue / 60) switch
        {
            0 => (chroma, x, 0.0),
            1 => (x, chroma, 0.0),
            2 => (0.0, chroma, x),
            3 => (0.0, x, chroma),
            4 => (x, 0.0, chroma),
            _ => (chroma, 0.0, x),
        };
        static byte Byte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return Color.FromRgb(Byte(r + m), Byte(g + m), Byte(b + m));
    }

    internal void UpdateAudioButtons()
    {
        var s = App.Settings.Current;
        BtnShuffle.IsActive = BtnShuffle.HasDot = s.Shuffle;
        BtnShuffle.ToolTip = s.Shuffle ? "Shuffle: on" : "Shuffle: off";
        BtnRepeat.IsActive = BtnRepeat.HasDot = s.Repeat != RepeatMode.Off;
        BtnRepeat.Icon = (Geometry)FindResource(s.Repeat == RepeatMode.One ? "Icon.RepeatOne" : "Icon.Repeat");
        BtnRepeat.ToolTip = s.Repeat switch
        {
            RepeatMode.All => "Repeat: the folder",
            RepeatMode.One => "Repeat: this song",
            _ => "Repeat: off",
        };
    }

    // one centred column: a big cover, the title, the artist, the format line, then the bar
    private void LayoutAudio()
    {
        var lyrics = audioLayout && !miniLayout && !previewLayout && hasLyrics && App.Settings.Current.ShowLyrics;
        LyricsPane.Visibility = lyrics ? Visibility.Visible : Visibility.Collapsed;
        CoverFrame.Visibility = Visibility.Visible;
        if (!audioLayout) return;
        double width = Root.ActualWidth, height = Root.ActualHeight;
        if (width <= 0 || height <= 0) return;
        if (miniLayout)
        {
            LayoutMini(width);
            return;
        }
        var bar = VideoBar.ActualHeight > 0 ? VideoBar.ActualHeight + VideoBar.Margin.Bottom : 74;
        // the side panel opens over the card, which stays where it is; words under it couldn't be read, so they make room
        if (lyrics && hostedDrawer is { IsOpen: true }) width = Math.Max(0, width - FolderDrawer.DrawerWidth - DrawerGap);
        var top = TopBar.Height + 12;
        var areaWidth = Math.Max(0, width - 2 * AudioSide);
        var areaHeight = Math.Max(0, height - top - bar - 16);
        AudioColumn.HorizontalAlignment = HorizontalAlignment.Center;
        AudioColumn.VerticalAlignment = VerticalAlignment.Center;
        AudioColumn.Margin = new Thickness(AudioSide, top, AudioSide, bar + 16);

        var beside = lyrics && width >= LyricsBeside;
        if (beside) areaWidth = (areaWidth - LyricsGap) * 0.45;
        var text = SetSongText(big: areaHeight >= 460 && !beside);
        // as big as the height allows with the longest text under it; the shorter text is centred with it
        var cover = Math.Max(48, Math.Min(CoverMax, Math.Min(areaWidth, areaHeight - text)));
        SongText.Width = Math.Min(areaWidth, Math.Max(cover + 80, SongTextMin));
        SetCover(cover, cover >= 200 ? 12 : 8);
        var free = Root.ActualWidth - width;
        if (beside)
        {
            SongText.Width = areaWidth;
            AudioColumn.HorizontalAlignment = HorizontalAlignment.Left;
            LyricsPane.Margin = new Thickness(AudioSide + areaWidth + LyricsGap, top, AudioSide + free, bar + 16);
        }
        else if (lyrics)
        {
            CoverFrame.Visibility = Visibility.Collapsed;
            SongText.Width = areaWidth;
            AudioColumn.HorizontalAlignment = HorizontalAlignment.Left;
            AudioColumn.VerticalAlignment = VerticalAlignment.Bottom;
            LyricsPane.Margin = new Thickness(AudioSide, top, AudioSide + free, bar + 16 + text);
        }
    }

    private void LayoutMini(double width)
    {
        AudioColumn.HorizontalAlignment = HorizontalAlignment.Left;
        AudioColumn.VerticalAlignment = VerticalAlignment.Top;
        AudioColumn.Margin = new Thickness(MiniSide, MiniTop, MiniSide, 0);
        Grid.SetRow(SongText, 0);
        Grid.SetColumn(SongText, 1);
        SongText.HorizontalAlignment = HorizontalAlignment.Left;
        SongText.Margin = new Thickness(14, 0, 0, 0);
        SongText.Width = Math.Max(0, width - 2 * MiniSide - MiniCover - 14);
        SongText.VerticalAlignment = VerticalAlignment.Center;
        SongTitle.FontSize = 15;
        SongTitle.LineHeight = 20;
        SongTitle.MaxHeight = 20;
        SongArtist.FontSize = 13;
        SongArtist.LineHeight = SongArtist.MaxHeight = 18;
        SongArtist.Margin = new Thickness(0, 2, 0, 0);
        SongDetails.Visibility = Visibility.Collapsed;
        foreach (var block in new[] { SongTitle, SongArtist, SongDetails }) block.TextAlignment = TextAlignment.Left;
        SetCover(MiniCover, 6);
    }

    // under the cover, centred; returns the room the longest text takes: two title lines, the artist and the format
    private double SetSongText(bool big)
    {
        Grid.SetRow(SongText, 1);
        Grid.SetColumn(SongText, 0);
        SongText.HorizontalAlignment = HorizontalAlignment.Center;
        SongText.VerticalAlignment = VerticalAlignment.Top;
        SongText.Margin = new Thickness(0, CoverGap, 0, 0);
        SongTitle.FontSize = big ? 32 : 22;
        SongTitle.LineHeight = big ? 38 : 28;
        SongTitle.MaxHeight = SongTitle.LineHeight * 2;
        SongArtist.FontSize = big ? 19 : 15;
        SongArtist.LineHeight = SongArtist.MaxHeight = big ? 24 : 20;
        SongArtist.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        SongArtist.Margin = new Thickness(0, big ? 8 : 4, 0, 0);
        SongDetails.FontSize = big ? 13 : 12;
        SongDetails.LineHeight = 17;
        SongDetails.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        SongDetails.Margin = new Thickness(0, big ? 12 : 8, 0, 0);
        SongDetails.Visibility = SongDetails.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var block in new[] { SongTitle, SongArtist, SongDetails }) block.TextAlignment = TextAlignment.Center;
        return CoverGap + SongTitle.MaxHeight + SongArtist.Margin.Top + SongArtist.LineHeight + SongDetails.Margin.Top + SongDetails.LineHeight;
    }

    private void SetCover(double size, double radius)
    {
        if (CoverBox.Width == size && CoverBox.Clip is RectangleGeometry { RadiusX: var r } && r == radius) return;
        CoverBox.Width = CoverBox.Height = size;
        CoverBox.Clip = new RectangleGeometry(new Rect(0, 0, size, size), radius, radius);
        CoverEdge.CornerRadius = new CornerRadius(radius);
        CoverNote.Width = CoverNote.Height = Math.Round(size * 0.36);
    }
}
