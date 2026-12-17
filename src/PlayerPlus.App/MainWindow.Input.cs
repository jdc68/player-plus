using System.Windows;
using System.Windows.Input;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Input;
using InputMode = PlayerPlus.Core.Input.InputMode;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private InputMode Scope => state.Mode switch
    {
        ChromeMode.Photo => InputMode.Photo,
        ChromeMode.Video => InputMode.Media,
        _ => InputMode.Empty,
    };

    // mouse gestures from the overlay: wheel and double click on the content
    internal bool HandleGesture(Gesture gesture)
    {
        var command = InputMap.Find(gesture, Scope);
        if (command == Command.None) return false;
        // audio has no picture to fill the screen with
        if (command == Command.Fullscreen && gesture.Code == Gesture.DoubleClick && currentPath != null
            && MediaFormats.KindOf(currentPath) == MediaKind.Audio)
        {
            command = Command.Maximize;
        }
        Run(command);
        return true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        // Alt turns every key into Key.System
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Mods(Keyboard.Modifiers);

        // while the list filter is on, typing belongs to it
        if (drawer is { IsFiltering: true })
        {
            if (drawer.FilterKey(key))
            {
                e.Handled = true;
                return;
            }
            // comes back as TextInput
            if (TypesText(key, mods)) return;
        }

        var command = InputMap.Find(new Gesture(KeyInterop.VirtualKeyFromKey(key), mods), Scope);
        if (command == Command.None) return;
        // a mapped key belongs to the player even before its feature exists: no list or button gets it
        e.Handled = true;
        Run(command);
        chrome?.Poke();
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (drawer is not { IsFiltering: true } || e.Text.Length == 0 || char.IsControl(e.Text[0])) return;
        drawer.TypeFilter(e.Text);
        e.Handled = true;
    }

    // commands of later stages (playback) do nothing yet
    internal void Run(Command command)
    {
        switch (command)
        {
            case Command.ZoomIn or Command.ZoomOut or Command.ZoomFit or Command.Zoom100 or Command.PixelMode
                or Command.PanLeft or Command.PanRight or Command.PanUp or Command.PanDown or Command.FitFill:
                Zoom(command);
                break;
            case Command.RotateLeft: RotatePhoto(-1); break;
            case Command.RotateRight: RotatePhoto(1); break;
            case Command.SaveRotation: SaveRotation(); break;
            case Command.PlayPause or Command.SeekBack or Command.SeekForward or Command.SeekBackLong or Command.SeekForwardLong
                or Command.VolumeUp or Command.VolumeDown or Command.Mute or Command.SpeedUp or Command.SpeedDown when state.Mode == ChromeMode.Video:
                RunPlayback(command);
                break;
            // on an animation Space pauses it, a running slideshow still stops first
            case Command.Slideshow when AnimationShown && !InSlideshow:
                chrome?.ShowToast(MediaHost.TogglePause() ? "Paused" : "Playing");
                break;
            case Command.GoToTime when state.Mode == ChromeMode.Video: GoToTime(); break;
            case Command.Subtitles when state.Mode == ChromeMode.Video: ToggleSubtitles(); break;
            case Command.AudioTrack when state.Mode == ChromeMode.Video: NextAudio(); break;
            case Command.Screenshot: SaveScreenshot(); break;
            case Command.AbLoop: ToggleLoop(); break;
            case Command.AspectRatio: NextAspect(); break;
            case Command.RotateVideo: RotateVideo(); break;
            case Command.PictureInPicture: TogglePip(); break;
            case Command.AlwaysOnTop: TogglePin(); break;
            case Command.FrameBack when MediaHost.Path != null: MediaHost.FrameStep(forward: false); break;
            case Command.FrameForward when MediaHost.Path != null: MediaHost.FrameStep(forward: true); break;
            case Command.Fullscreen: ToggleFullscreen(); break;
            case Command.ExitFullscreen: Escape(); break;
            case Command.Maximize: ToggleMaximize(); break;
            case Command.Slideshow: ToggleSlideshow(); break;
            case Command.Info: ToggleInfo(); break;
            case Command.SetWallpaper: SetWallpaper(); break;
            case Command.PreviousFile: Step(-1); break;
            case Command.NextFile: Step(1); break;
            case Command.PreviousFolder: StepFolder(-1); break;
            case Command.NextFolder: StepFolder(1); break;
            case Command.NextKind: StepKind(1); break;
            case Command.PreviousKind: StepKind(-1); break;
            case Command.TogglePanel: TogglePanel(); break;
            case Command.FilterPanel: drawer?.BeginFilter(); break;
            case Command.CopyFile: CopyFiles(); break;
            case Command.CopyPicture: CopyPicture(); break;
            case Command.Delete: DeleteFiles(); break;
            case Command.ShowInFolder: ShowInFolder(); break;
            case Command.OpenFile: PickFile(); break;
            case Command.OpenFolder: PickFolder(); break;
            case Command.Settings: OpenSettings(); break;
        }
    }

    private static KeyMods Mods(ModifierKeys keys) =>
        (keys.HasFlag(ModifierKeys.Control) ? KeyMods.Ctrl : 0)
        | (keys.HasFlag(ModifierKeys.Shift) ? KeyMods.Shift : 0)
        | (keys.HasFlag(ModifierKeys.Alt) ? KeyMods.Alt : 0);

    internal static KeyMods CurrentMods => Mods(Keyboard.Modifiers);

    // keys that come back as TextInput: letters, digits, space, punctuation
    private static bool TypesText(Key key, KeyMods mods) =>
        (mods & (KeyMods.Ctrl | KeyMods.Alt)) == 0
        && key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.Divide or Key.Space
            or >= Key.Oem1 and <= Key.Oem102;
}
