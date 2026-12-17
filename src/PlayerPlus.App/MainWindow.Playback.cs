using System.Windows.Threading;
using PlayerPlus.Core.Input;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private const double SeekStep = 5;
    private const double LongSeekFactor = 3;
    private const double VolumeStep = 5;

    // a wheel spin is one write, not twenty
    private readonly DispatcherTimer volumeSave = new() { Interval = TimeSpan.FromSeconds(1) };

    private void WirePlayback()
    {
        MediaHost.SetVolume(App.Settings.Current.Volume);
        volumeSave.Tick += (_, _) => SaveVolume();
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
        }
        // the wheel isn't a key, it shows the controls here
        chrome?.Poke();
    }
}
