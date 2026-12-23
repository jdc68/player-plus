using System.IO;
using System.Windows.Threading;
using PlayerPlus.App.Views;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Input;
using PlayerPlus.Core.Playback;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private const double LongSeekFactor = 3;
    private const double VolumeStep = 5;

    // a wheel spin is one write, not twenty
    private readonly DispatcherTimer volumeSave = new() { Interval = TimeSpan.FromSeconds(1) };

    private void WirePlayback()
    {
        MediaHost.SetVolume(App.Settings.Current.Volume);
        volumeSave.Tick += (_, _) => SaveVolume();
        WireTracks();
        WireVideoZoom();
        MediaHost.Leaving += (path, position, duration) =>
        {
            App.Positions.Remember(path, position, duration, DateTime.UtcNow);
            SavePositions(wait: false);
        };
        MediaHost.Ended += () =>
        {
            if (PlaysOn) Step(1);
        };
    }

    internal void SetVolume(double percent)
    {
        MediaHost.SetVolume(percent);
        App.Settings.Current.Volume = (int)MediaHost.Volume;
        volumeSave.Stop();
        volumeSave.Start();
    }

    private void SaveVolume()
    {
        if (!volumeSave.IsEnabled) return;
        volumeSave.Stop();
        SaveSettings();
    }

    private static double SeekStep => App.Settings.Current.SeekStep;

    internal void SetSeekStep(int seconds)
    {
        App.Settings.Current.SeekSeconds = seconds;
        SaveSettings();
        chrome?.UpdateSeekStep();
        chrome?.ShowToast($"Seek step {seconds} s");
    }

    // a long video goes on where it was left
    private void PlayMedia(string path)
    {
        // the queued song is already playing
        if (advancing && string.Equals(MediaHost.Path, path, StringComparison.OrdinalIgnoreCase)) return;
        var start = App.Positions.Find(path);
        StopVideoZoom();
        videoShown = videoTarget = default;
        chrome?.UpdateVideoZoom(default, map: false);
        var song = MediaFormats.KindOf(path) == MediaKind.Audio;
        MediaHost.Play(path, start: start, audio: song, loop: song && App.Settings.Current.Repeat == RepeatMode.One);
        if (start is not { } at) return;
        var text = $"Resumed at {ChromeWindow.Clock(at, at)}";
        // on a cold start the overlay comes after the video
        if (chrome != null) chrome.ShowToast(text);
        else pendingToast = text;
    }

    private string? pendingToast;

    private static void SavePositions(bool wait)
    {
        var store = App.Positions;
        if (!store.IsDirty) return;
        var save = Task.Run(() =>
        {
            try
            {
                store.Save();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // the place is lost, the video still plays
            }
        });
        if (wait) save.Wait(TimeSpan.FromSeconds(2));
    }

    // repeating the folder goes on to the next song whatever the switch says
    private bool PlaysOn => !InPreview && (SongShown
        ? App.Settings.Current.SongAutoNext || App.Settings.Current.Repeat == RepeatMode.All
        : App.Settings.Current.AutoNext && state.Mode == ChromeMode.Video);

    internal void ToggleAutoNext()
    {
        var s = App.Settings.Current;
        var on = SongShown ? s.SongAutoNext = !s.SongAutoNext : s.AutoNext = !s.AutoNext;
        SaveSettings();
        chrome?.UpdateAutoNext();
        chrome?.ShowToast(on ? "Play next automatically" : "Stop at the end");
        QueueNext();
    }

    internal void SetSpeed(double speed)
    {
        if (SongShown)
        {
            chrome?.ShowToast("Music always plays at 1×");
            return;
        }
        MediaHost.SetSpeed(speed);
        chrome?.ShowToast($"Speed {PlaybackSpeed.Label(speed)}");
    }

    private void GoToTime()
    {
        if (MediaHost.Path == null || MediaHost.Duration <= 0) return;
        var dialog = new TimeDialog(MediaHost.Position, MediaHost.Duration);
        if (ShowModal(dialog)) MediaHost.Seek(dialog.Seconds);
    }

    private void RunPlayback(Command command)
    {
        switch (command)
        {
            case Command.PlayPause: MediaHost.TogglePause(); break;
            case Command.SeekBack: MediaHost.SeekBy(-SeekStep); break;
            case Command.SeekForward: MediaHost.SeekBy(SeekStep); break;
            case Command.SeekBackLong: MediaHost.SeekBy(-SeekStep * LongSeekFactor); break;
            case Command.SeekForwardLong: MediaHost.SeekBy(SeekStep * LongSeekFactor); break;
            case Command.VolumeUp: SetVolume(MediaHost.Volume + VolumeStep); break;
            case Command.VolumeDown: SetVolume(MediaHost.Volume - VolumeStep); break;
            case Command.Mute: MediaHost.ToggleMute(); break;
            case Command.SpeedUp: SetSpeed(PlaybackSpeed.Step(MediaHost.Speed, 1)); break;
            case Command.SpeedDown: SetSpeed(PlaybackSpeed.Step(MediaHost.Speed, -1)); break;
        }
        // the wheel isn't a key, it shows the controls here
        chrome?.Poke();
    }
}
