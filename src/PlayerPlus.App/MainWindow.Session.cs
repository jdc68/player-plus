using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using PlayerPlus.Core.Input;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private const int APPCOMMAND_MEDIA_NEXTTRACK = 11;
    private const int APPCOMMAND_MEDIA_PREVIOUSTRACK = 12;
    private const int APPCOMMAND_MEDIA_PLAY_PAUSE = 14;
    private const int APPCOMMAND_MEDIA_PLAY = 46;
    private const int APPCOMMAND_MEDIA_PAUSE = 47;

    private MediaSession? session;
    private bool sessionQueued;
    private bool? thumbPaused;
    private readonly DispatcherTimer sessionClock = new() { Interval = TimeSpan.FromSeconds(1) };
    private ThumbButtonInfo? thumbPlay;

    private void WireSession()
    {
        sessionClock.Tick += (_, _) => UpdateSessionState();
        MediaHost.Changed += UpdateSessionState;
    }

    // after the frame: the WinRT player behind the overlay costs a few ms to make
    private void UpdateSession()
    {
        if (sessionQueued) return;
        sessionQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            sessionQueued = false;
            ShowSession();
        });
    }

    // the system overlay shows the song's tags and cover, or the video's name
    private void ShowSession()
    {
        var media = state.Mode == ChromeMode.Video && currentPath != null && IsVisible && !prewarming && !InPreview;
        ShowThumbButtons(media);
        if (!media)
        {
            session?.Hide();
            sessionClock.Stop();
            return;
        }
        if (session == null)
        {
            session = new MediaSession(Dispatcher);
            session.Pressed += command => Run(command);
            session.SeekRequested += seconds => MediaHost.Seek(seconds);
        }
        var name = Path.GetFileNameWithoutExtension(currentPath!);
        if (SongShown) session.Show(songTags?.Title ?? name, songTags?.Artist, songTags?.Album, music: true, songCover);
        else session.Show(name, null, null, music: false, null);
        UpdateSessionState();
    }

    private void UpdateSessionState()
    {
        var playing = !MediaHost.Paused && !MediaHost.AtEnd && MediaHost.Path != null;
        if (thumbPlay != null && thumbPaused != !playing)
        {
            thumbPaused = !playing;
            thumbPlay.ImageSource = ThumbIcon(playing ? "Icon.Pause" : "Icon.Play");
            thumbPlay.Description = playing ? "Pause" : "Play";
        }
        if (session is not { IsActive: true }) return;
        session.SetState(playing, MediaHost.Position, MediaHost.Duration);
        if (playing) sessionClock.Start();
        else sessionClock.Stop();
    }

    // previous, play or pause, next on the taskbar thumbnail
    private void ShowThumbButtons(bool show)
    {
        if (!show)
        {
            if (TaskbarItemInfo != null) TaskbarItemInfo.ThumbButtonInfos.Clear();
            thumbPlay = null;
            return;
        }
        if (thumbPlay != null) return;
        ThumbButtonInfo Button(string icon, string tip, Command command)
        {
            var button = new ThumbButtonInfo { ImageSource = ThumbIcon(icon), Description = tip, DismissWhenClicked = false };
            button.Click += (_, _) => Run(command);
            return button;
        }
        thumbPaused = null;
        thumbPlay = Button("Icon.Pause", "Pause", Command.PlayPause);
        TaskbarItemInfo ??= new TaskbarItemInfo();
        TaskbarItemInfo.ThumbButtonInfos.Clear();
        TaskbarItemInfo.ThumbButtonInfos.Add(Button("Icon.Prev", "Previous", Command.PreviousFile));
        TaskbarItemInfo.ThumbButtonInfos.Add(thumbPlay);
        TaskbarItemInfo.ThumbButtonInfos.Add(Button("Icon.Next", "Next", Command.NextFile));
        UpdateSessionState();
    }

    private ImageSource ThumbIcon(string key)
    {
        var pen = new Pen(Brushes.White, 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 24, 24))));
        group.Children.Add(new GeometryDrawing(null, pen, (Geometry)FindResource(key)));
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    // keyboards and remotes that send the command itself, not a media key
    private bool HandleAppCommand(nint lParam)
    {
        var command = (int)((lParam.ToInt64() >> 16) & 0x0FFF) switch
        {
            APPCOMMAND_MEDIA_PLAY_PAUSE => Command.PlayPause,
            APPCOMMAND_MEDIA_PLAY => MediaHost.Paused || MediaHost.AtEnd ? Command.PlayPause : Command.None,
            APPCOMMAND_MEDIA_PAUSE => MediaHost.Paused ? Command.None : Command.PlayPause,
            APPCOMMAND_MEDIA_NEXTTRACK => Command.NextFile,
            APPCOMMAND_MEDIA_PREVIOUSTRACK => Command.PreviousFile,
            _ => (Command?)null,
        };
        if (command is not { } c) return false;
        if (state.Mode == ChromeMode.Video && c != Command.None) Run(c);
        return true;
    }
}
