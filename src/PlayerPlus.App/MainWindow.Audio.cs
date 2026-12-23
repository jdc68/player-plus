using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Playback;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

public partial class MainWindow
{
    // the mini player, in DIP; it can't be resized
    private const double MiniWidth = 360;
    private const double MiniHeight = 190;

    private User32.WINDOWPLACEMENT? beforeMini;
    private (double Width, double Height) minBeforeMini;
    private AudioTags? songTags;
    private ImageSource? songCover;
    private IReadOnlyList<LyricLine> songLyrics = [];
    private List<string>? shuffleOrder;
    private readonly Random shuffleRandom = new();
    private bool advancing;

    internal bool InMini => beforeMini != null;

    private bool SongShown => state.Mode == ChromeMode.Video && CurrentKind == MediaKind.Audio;

    private void WireAudio()
    {
        MediaHost.TagsRead += () =>
        {
            if (MediaHost.Tags is not { } tags || !SongShown || !Same(MediaHost.Path, currentPath)) return;
            ShowSong(tags);
            UpdateSession();
        };
        MediaHost.Resumed += QueueNext;
        MediaHost.Advanced += path =>
        {
            if (!SongShown) return;
            PerfLog.SongAdvanced(path);
            advancing = true;
            try
            {
                ShowFile(path, fromPanel: true);
            }
            finally
            {
                advancing = false;
            }
        };
        StateChanged += (_, _) =>
        {
            // snapped to the top of the screen
            if (InMini && WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        };
    }

    // a song plays in the window as it is, or in the mini player if it was left there
    private void EnterAudio()
    {
        if (InPip) LeavePip();
        chrome?.SetAudio(true);
        if (App.Settings.Current.MiniPlayer && !InPreview) EnterMini();
    }

    private void LeaveAudio()
    {
        LeaveMini();
        songTags = null;
        songCover = null;
        songLyrics = [];
        chrome?.ShowLyrics([]);
        chrome?.SetAudio(false);
    }

    internal void ToggleMiniPlayer()
    {
        if (!SongShown) return;
        var on = App.Settings.Current.MiniPlayer = !InMini;
        SaveSettings();
        if (on) EnterMini();
        else LeaveMini();
    }

    private void EnterMini()
    {
        if (InMini) return;
        if (IsFullscreen) LeaveFullscreen();
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        // on a cold start the big window gets its place first, to come back to
        if (!placed) Center();
        beforeMini = User32.Placement(hwnd);
        minBeforeMini = (MinWidth, MinHeight);
        var rect = MiniRect(hwnd);
        Quietly(() =>
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            // set while maximized, the limits would squeeze the big window first
            MinWidth = MaxWidth = MiniWidth;
            MinHeight = MaxHeight = MiniHeight;
            User32.SetWindowPos(hwnd, 0, rect.Left, rect.Top, rect.Width, rect.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        });
        placed = true;
        chrome?.SetMini(true);
        SyncPanels();
    }

    private void LeaveMini()
    {
        if (beforeMini is not { } placement) return;
        RememberMiniPlace();
        beforeMini = null;
        chrome?.SetMini(false);
        var maximized = placement.ShowCmd == User32.SW_SHOWMAXIMIZED;
        // a hidden window stays hidden, Windows would show it for the placement
        if (!IsVisible) placement.ShowCmd = User32.SW_HIDE;
        Quietly(() =>
        {
            // the minimum after the placement: set first, it would stretch the small window
            MaxWidth = MaxHeight = double.PositiveInfinity;
            User32.SetWindowPlacement(Hwnd, placement);
            (MinWidth, MinHeight) = minBeforeMini;
        });
        if (!IsVisible && maximized) WindowState = WindowState.Maximized;
        SyncPanels();
    }

    // where the mini player was last, if that screen is still there; else the corner of this one
    private User32.RECT MiniRect(nint hwnd)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Round(MiniWidth * scale), h = (int)Math.Round(MiniHeight * scale);
        var s = App.Settings.Current;
        if (s.MiniPlayerX is { } x && s.MiniPlayerY is { } y)
        {
            var area = User32.WorkAreaAt(x + w / 2, y + h / 2);
            if (x + w / 2 >= area.Left && x + w / 2 < area.Right && y >= area.Top && y + 40 < area.Bottom)
                return new User32.RECT(x, y, x + w, y + h);
        }
        var (cx, cy) = TestScreen() ?? Middle(hwnd);
        var work = User32.WorkAreaAt(cx, cy);
        var margin = (int)(16 * scale);
        int left = Math.Max(work.Left, work.Right - w - margin), top = Math.Max(work.Top, work.Bottom - h - margin);
        return new User32.RECT(left, top, left + w, top + h);
    }

    private static (int X, int Y) Middle(nint hwnd)
    {
        User32.GetWindowRect(hwnd, out var r);
        return (r.Left + r.Width / 2, r.Top + r.Height / 2);
    }

    private void RememberMiniPlace()
    {
        if (!InMini || Hwnd == 0 || WindowState != WindowState.Normal) return;
        User32.GetWindowRect(Hwnd, out var r);
        var s = App.Settings.Current;
        if (s.MiniPlayerX == r.Left && s.MiniPlayerY == r.Top) return;
        s.MiniPlayerX = r.Left;
        s.MiniPlayerY = r.Top;
        SaveSettings();
    }

    // the file name until the tags are read, the cover from the file or its folder
    private void ShowSongFile(string path)
    {
        ShowSong(new AudioTags(Path.GetFileNameWithoutExtension(path), null, null, null, null));
        songCover = null;
        chrome?.ShowCover(null, Path.GetDirectoryName(path));
        LoadLyrics(path);
        AudioCover.Load(path, cover =>
        {
            if (!Same(path, currentPath)) return;
            songCover = cover;
            chrome?.ShowCover(cover, Path.GetDirectoryName(path));
            UpdateSession();
        });
    }

    private async void LoadLyrics(string path)
    {
        songLyrics = [];
        var words = await Task.Run(() => Lyrics.Load(path));
        if (!Same(path, currentPath) || !SongShown) return;
        songLyrics = words;
        chrome?.ShowLyrics(words);
    }

    internal void ToggleLyrics()
    {
        if (songLyrics.Count == 0)
        {
            chrome?.ShowToast("No lyrics: put an .lrc file with the song's name next to it");
            return;
        }
        App.Settings.Current.ShowLyrics = !App.Settings.Current.ShowLyrics;
        SaveSettings();
        chrome?.UpdateLyrics();
    }

    private void ShowSong(AudioTags tags)
    {
        songTags = tags;
        chrome?.ShowSong(tags);
    }

    internal void ToggleShuffle()
    {
        var on = App.Settings.Current.Shuffle = !App.Settings.Current.Shuffle;
        shuffleOrder = null;
        SaveSettings();
        chrome?.UpdateAudioButtons();
        chrome?.ShowToast(on ? "Shuffle on" : "Shuffle off");
        QueueNext();
        SyncPanels();
    }

    internal void CycleRepeat()
    {
        var repeat = App.Settings.Current.Repeat = TrackOrder.NextRepeat(App.Settings.Current.Repeat);
        SaveSettings();
        chrome?.UpdateAudioButtons();
        chrome?.ShowToast(repeat switch
        {
            RepeatMode.All => "Repeat the folder",
            RepeatMode.One => "Repeat this song",
            _ => "Repeat off",
        });
        if (SongShown) MediaHost.SetLoop(repeat == RepeatMode.One);
        QueueNext();
        SyncPanels();
    }

    private List<string> FolderSongs()
    {
        if (folder == null || currentPath == null) return [];
        var items = folder.IndexOf(currentPath) >= 0 ? folder.Items : folder.AllItems;
        return items.Where(e => e.Kind == MediaKind.Audio).Select(e => e.Path).ToList();
    }

    // the song after this one, shuffled or in folder order; round the end with repeat all, as in Spotify
    private string? SongAfter(int step)
    {
        if (currentPath == null) return null;
        var songs = FolderSongs();
        var s = App.Settings.Current;
        if (s.Shuffle)
        {
            if (shuffleOrder == null || shuffleOrder.Count != songs.Count || !shuffleOrder.Any(t => Same(t, currentPath)))
                shuffleOrder = TrackOrder.Shuffle(songs, currentPath, shuffleRandom);
            songs = shuffleOrder;
        }
        var i = songs.FindIndex(t => Same(t, currentPath));
        var next = TrackOrder.Step(songs.Count, i, step, wrap: s.Repeat == RepeatMode.All);
        return next >= 0 ? songs[next] : null;
    }

    private void StepSong(int step)
    {
        if (SongAfter(step) is { } next) ShowFile(next, fromPanel: true);
    }

    // the next song waits in mpv, so a live album runs on without a gap
    private void QueueNext()
    {
        // a song already over would jump to the queued one at once, under a seek meant for it
        if (!SongShown || !Same(MediaHost.Path, currentPath) || MediaHost.AtEnd) return;
        var next = App.Settings.Current.Repeat != RepeatMode.One && PlaysOn ? SongAfter(1) : null;
        MediaHost.Queue(Same(next, currentPath) ? null : next);
    }

    private static bool Same(string? a, string? b) => a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
