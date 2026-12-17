using System.Windows.Threading;
using PlayerPlus.App.Views;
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
        MediaHost.Ended += () =>
        {
            if (App.Settings.Current.AutoNext && state.Mode == ChromeMode.Video) Step(1);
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

    internal void ToggleAutoNext()
    {
        var on = App.Settings.Current.AutoNext = !App.Settings.Current.AutoNext;
        SaveSettings();
        chrome?.UpdateAutoNext();
        chrome?.ShowToast(on ? "Play next automatically" : "Stop at the end");
    }

    internal void SetSpeed(double speed)
    {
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
