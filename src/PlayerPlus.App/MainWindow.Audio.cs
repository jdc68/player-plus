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
    private const double AudioWidth = 400;
    private const double AudioHeight = 600;
    private const double AudioMinWidth = 320;
    private const double AudioMinHeight = 440;

    private User32.WINDOWPLACEMENT? beforeAudio;
    private (double Width, double Height) minBeforeAudio;
    private AudioTags? songTags;
    private ImageSource? songCover;
    private List<string>? shuffleOrder;
    private readonly Random shuffleRandom = new();
    private bool advancing;

    // the compact song window is on screen
    internal bool InAudio => beforeAudio != null;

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
    }

    // a song shrinks the window to the card; photos and videos get the window back as it was
    private void EnterAudio()
    {
        if (InAudio) return;
        if (InPip) LeavePip();
        if (IsFullscreen) LeaveFullscreen();
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        // on a cold start the big window gets its place first, to come back to
        if (!placed) Center();
        beforeAudio = User32.Placement(hwnd);
        minBeforeAudio = (MinWidth, MinHeight);
        MinWidth = AudioMinWidth;
        MinHeight = AudioMinHeight;
        var rect = AudioRect(hwnd);
        Quietly(() =>
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            User32.SetWindowPos(hwnd, 0, rect.Left, rect.Top, rect.Width, rect.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        });
        placed = true;
        chrome?.SetAudio(true);
    }

    private void LeaveAudio()
    {
        if (beforeAudio is not { } placement) return;
        RememberAudioPlace();
        beforeAudio = null;
        songTags = null;
        songCover = null;
        (MinWidth, MinHeight) = minBeforeAudio;
        chrome?.SetAudio(false);
        var maximized = placement.ShowCmd == User32.SW_SHOWMAXIMIZED;
        // a hidden window stays hidden, Windows would show it for the placement
        if (!IsVisible) placement.ShowCmd = User32.SW_HIDE;
        Quietly(() => User32.SetWindowPlacement(Hwnd, placement));
        if (!IsVisible && maximized) WindowState = WindowState.Maximized;
    }

    // where the song window was last, if that screen is still there; else in the middle of this one
    private User32.RECT AudioRect(nint hwnd)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)Math.Round(AudioWidth * scale), h = (int)Math.Round(AudioHeight * scale);
        var s = App.Settings.Current;
        if (s.AudioWindowX is { } x && s.AudioWindowY is { } y)
        {
            var area = User32.WorkAreaAt(x + w / 2, y + h / 2);
            if (x + w / 2 >= area.Left && x + w / 2 < area.Right && y >= area.Top && y + 40 < area.Bottom)
                return new User32.RECT(x, y, x + w, y + h);
        }
        var (cx, cy) = TestScreen() ?? Middle(hwnd);
        var work = User32.WorkAreaAt(cx, cy);
        var left = Math.Clamp(cx - w / 2, work.Left, Math.Max(work.Left, work.Right - w));
        var top = Math.Clamp(cy - h / 2, work.Top, Math.Max(work.Top, work.Bottom - h));
        return new User32.RECT(left, top, left + w, top + h);
    }

    private static (int X, int Y) Middle(nint hwnd)
    {
        User32.GetWindowRect(hwnd, out var r);
        return (r.Left + r.Width / 2, r.Top + r.Height / 2);
    }

    private void RememberAudioPlace()
    {
        if (!InAudio || Hwnd == 0 || WindowState != WindowState.Normal || IsFullscreen) return;
        User32.GetWindowRect(Hwnd, out var r);
        var s = App.Settings.Current;
        if (s.AudioWindowX == r.Left && s.AudioWindowY == r.Top) return;
        s.AudioWindowX = r.Left;
        s.AudioWindowY = r.Top;
        SaveSettings();
    }

    // the file name until the tags are read, the cover from the file or its folder
    private void ShowSongFile(string path)
    {
        ShowSong(new AudioTags(Path.GetFileNameWithoutExtension(path), null, null, null, null));
        songCover = null;
        chrome?.ShowCover(null);
        AudioCover.Load(path, cover =>
        {
            if (!Same(path, currentPath)) return;
            songCover = cover;
            chrome?.ShowCover(cover);
            UpdateSession();
        });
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

    // the song after this one, shuffled or in folder order; round the end with repeat all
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
        var next = TrackOrder.Step(songs.Count, i, step, wrap: s.Shuffle || s.Repeat == RepeatMode.All);
        return next >= 0 ? songs[next] : null;
    }

    private void StepSong(int step)
    {
        if (SongAfter(step) is { } next) ShowFile(next, fromPanel: true);
    }

    // at the end of a song: the next one with auto next or repeat all
    private bool PlaysOn => App.Settings.Current.AutoNext || App.Settings.Current.Repeat == RepeatMode.All;

    // the next song waits in mpv, so a live album runs on without a gap
    private void QueueNext()
    {
        // a song already over would jump to the queued one at once, under a seek meant for it
        if (!SongShown || !Same(MediaHost.Path, currentPath) || MediaHost.AtEnd) return;
        var next = PlaysOn && App.Settings.Current.Repeat != RepeatMode.One ? SongAfter(1) : null;
        MediaHost.Queue(Same(next, currentPath) ? null : next);
    }

    private static bool Same(string? a, string? b) => a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
