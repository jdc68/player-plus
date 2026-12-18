using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Playback;
using WinPlayer = Windows.Media.Playback.MediaPlayer;
using Windows.Storage.Streams;
using PlayerPlus.Core.Input;

namespace PlayerPlus.App;

internal sealed class MediaSession
{
    private readonly Dispatcher dispatcher;
    private WinPlayer? player;
    private SystemMediaTransportControls? controls;
    private bool failed;

    public MediaSession(Dispatcher dispatcher) => this.dispatcher = dispatcher;

    public event Action<Command>? Pressed;
    public event Action<double>? SeekRequested;

    public bool IsActive { get; private set; }

    public void Show(string title, string? artist, string? album, bool music, ImageSource? cover)
    {
        if (Controls() is not { } c) return;
        try
        {
            var updater = c.DisplayUpdater;
            updater.ClearAll();
            updater.Type = music ? MediaPlaybackType.Music : MediaPlaybackType.Video;
            if (music)
            {
                updater.MusicProperties.Title = title;
                updater.MusicProperties.Artist = artist ?? "";
                updater.MusicProperties.AlbumTitle = album ?? "";
            }
            else
            {
                updater.VideoProperties.Title = title;
            }
            if (Png(cover) is { } png) updater.Thumbnail = RandomAccessStreamReference.CreateFromStream(InMemory(png));
            updater.Update();
            c.IsEnabled = c.IsPlayEnabled = c.IsPauseEnabled = c.IsNextEnabled = c.IsPreviousEnabled = true;
            IsActive = true;
        }
        catch (COMException)
        {
        }
    }

    public void SetState(bool playing, double position, double duration)
    {
        if (!IsActive || controls is not { } c) return;
        try
        {
            c.PlaybackStatus = playing ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
            if (duration <= 0) return;
            c.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
            {
                StartTime = TimeSpan.Zero,
                MinSeekTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromSeconds(duration),
                MaxSeekTime = TimeSpan.FromSeconds(duration),
                Position = TimeSpan.FromSeconds(Math.Clamp(position, 0, duration)),
            });
        }
        catch (COMException)
        {
        }
    }

    public void Hide()
    {
        if (!IsActive || controls is not { } c) return;
        IsActive = false;
        try
        {
            c.PlaybackStatus = MediaPlaybackStatus.Closed;
            c.DisplayUpdater.ClearAll();
            c.DisplayUpdater.Update();
            c.IsEnabled = false;
        }
        catch (COMException)
        {
        }
    }

    private SystemMediaTransportControls? Controls()
    {
        if (controls != null || failed) return controls;
        try
        {
            // a WinRT player that plays nothing lends us its overlay; its own command handling off, the buttons come to us
            player = new WinPlayer();
            player.CommandManager.IsEnabled = false;
            controls = player.SystemMediaTransportControls;
            controls.ButtonPressed += OnButton;
            controls.PlaybackPositionChangeRequested += (_, e) =>
                dispatcher.BeginInvoke(() => SeekRequested?.Invoke(e.RequestedPlaybackPosition.TotalSeconds));
        }
        catch (Exception e) when (e is COMException or TypeLoadException or InvalidCastException or UnauthorizedAccessException)
        {
            failed = true;
            controls = null;
        }
        return controls;
    }

    private void OnButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs e)
    {
        Command? command = e.Button switch
        {
            SystemMediaTransportControlsButton.Play or SystemMediaTransportControlsButton.Pause => Command.PlayPause,
            SystemMediaTransportControlsButton.Next => Command.NextFile,
            SystemMediaTransportControlsButton.Previous => Command.PreviousFile,
            _ => null,
        };
        var wantsPlay = e.Button == SystemMediaTransportControlsButton.Play;
        var wantsPause = e.Button == SystemMediaTransportControlsButton.Pause;
        if (command is not { } c) return;
        dispatcher.BeginInvoke(() =>
        {
            // play on a playing file or pause on a paused one does nothing
            if (wantsPlay && sender.PlaybackStatus == MediaPlaybackStatus.Playing) return;
            if (wantsPause && sender.PlaybackStatus != MediaPlaybackStatus.Playing) return;
            Pressed?.Invoke(c);
        });
    }

    // the overlay reads the picture from another process, a wrapped .NET stream doesn't get there
    private static InMemoryRandomAccessStream InMemory(byte[] bytes)
    {
        var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            writer.StoreAsync().AsTask().GetAwaiter().GetResult();
            writer.FlushAsync().AsTask().GetAwaiter().GetResult();
            writer.DetachStream();
        }
        stream.Seek(0);
        return stream;
    }

    private static byte[]? Png(ImageSource? cover)
    {
        if (cover is not BitmapSource bitmap) return null;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
