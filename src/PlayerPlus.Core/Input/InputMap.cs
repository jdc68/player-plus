namespace PlayerPlus.Core.Input;

public enum Command
{
    None,
    PlayPause,
    Slideshow,
    SeekBack,
    SeekForward,
    SeekBackLong,
    SeekForwardLong,
    FrameBack,
    FrameForward,
    GoToTime,
    SpeedDown,
    SpeedUp,
    VolumeUp,
    VolumeDown,
    Mute,
    Subtitles,
    AudioTrack,
    Screenshot,
    AbLoop,
    AspectRatio,
    RotateVideo,
    PictureInPicture,
    AlwaysOnTop,
    PreviousFile,
    NextFile,
    PreviousFolder,
    NextFolder,
    NextKind,
    PreviousKind,
    ZoomIn,
    ZoomOut,
    ZoomFit,
    Zoom100,
    FitFill,
    PanLeft,
    PanRight,
    PanUp,
    PanDown,
    PixelMode,
    RotateLeft,
    RotateRight,
    SaveRotation,
    SetWallpaper,
    Fullscreen,
    ExitFullscreen,
    Maximize,
    Info,
    TogglePanel,
    FilterPanel,
    CopyFile,
    CopyPicture,
    Delete,
    ShowInFolder,
    OpenFile,
    OpenFolder,
    Settings,
}

[Flags]
public enum InputMode
{
    Empty = 1,
    Photo = 2,
    Media = 4,
    File = Photo | Media,
    Any = Empty | Photo | Media,
}

[Flags]
public enum KeyMods
{
    None = 0,
    Ctrl = 1,
    Shift = 2,
    Alt = 4,
}

public readonly record struct Gesture(int Code, KeyMods Mods = KeyMods.None)
{
    public const int WheelUp = 0x1001;
    public const int WheelDown = 0x1002;
    public const int DoubleClick = 0x1003;

    public override string ToString()
    {
        var mods = string.Concat(
            Mods.HasFlag(KeyMods.Ctrl) ? "Ctrl+" : "",
            Mods.HasFlag(KeyMods.Shift) ? "Shift+" : "",
            Mods.HasFlag(KeyMods.Alt) ? "Alt+" : "");
        return mods + Code switch
        {
            WheelUp => "Wheel up",
            WheelDown => "Wheel down",
            DoubleClick => "Double click",
            >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)Code).ToString(),
            _ => Vk.Names.GetValueOrDefault(Code, $"0x{Code:X2}"),
        };
    }
}

public sealed record Binding(Gesture Gesture, InputMode Scope, Command Command);

public static class Vk
{
    public const int Tab = 0x09, Enter = 0x0D, Escape = 0x1B, Space = 0x20;
    public const int PageUp = 0x21, PageDown = 0x22, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Delete = 0x2E;
    public const int NumPad0 = 0x60, NumPad1 = 0x61, Add = 0x6B, Subtract = 0x6D, F4 = 0x73;
    public const int MediaNext = 0xB0, MediaPrevious = 0xB1, MediaPlayPause = 0xB3;
    public const int OemPlus = 0xBB, OemComma = 0xBC, OemMinus = 0xBD, OemPeriod = 0xBE, OemOpenBracket = 0xDB, OemCloseBracket = 0xDD;

    internal static readonly Dictionary<int, string> Names = new()
    {
        [Tab] = "Tab", [Enter] = "Enter", [Escape] = "Esc", [Space] = "Space",
        [PageUp] = "PgUp", [PageDown] = "PgDn", [Left] = "Left", [Up] = "Up", [Right] = "Right", [Down] = "Down", [Delete] = "Del",
        [NumPad0] = "Num0", [NumPad1] = "Num1", [Add] = "Num+", [Subtract] = "Num-", [F4] = "F4",
        [MediaNext] = "Next track", [MediaPrevious] = "Previous track", [MediaPlayPause] = "Play/Pause",
        [OemPlus] = "=", [OemComma] = ",", [OemMinus] = "-", [OemPeriod] = ".", [OemOpenBracket] = "[", [OemCloseBracket] = "]",
    };
}

public static class InputMap
{
    private static readonly Dictionary<Gesture, Binding[]> ByGesture;

    static InputMap()
    {
        Bindings = Build();
        ByGesture = Bindings.GroupBy(b => b.Gesture).ToDictionary(g => g.Key, g => g.ToArray());
    }

    public static IReadOnlyList<Binding> Bindings { get; }

    // the first key of a command, for menus and tooltips; mouse gestures only when no key exists
    public static string ShortcutFor(Command command)
    {
        var bindings = Bindings.Where(b => b.Command == command).ToList();
        var key = bindings.FirstOrDefault(b => b.Gesture.Code < Gesture.WheelUp) ?? bindings.FirstOrDefault();
        return key?.Gesture.ToString() ?? "";
    }

    public static Command Find(Gesture gesture, InputMode scope)
    {
        if (!ByGesture.TryGetValue(gesture, out var bindings)) return Command.None;
        foreach (var b in bindings)
        {
            if ((b.Scope & scope) != 0) return b.Command;
        }
        return Command.None;
    }

    // table 4.8; virtual keys go by position, so [ ] , . work on any layout
    private static List<Binding> Build()
    {
        const KeyMods ctrl = KeyMods.Ctrl, shift = KeyMods.Shift, alt = KeyMods.Alt;
        const InputMode photo = InputMode.Photo, media = InputMode.Media, file = InputMode.File, any = InputMode.Any;
        var list = new List<Binding>();
        void Add(int code, KeyMods mods, InputMode scope, Command command) => list.Add(new(new Gesture(code, mods), scope, command));
        void Key(int code, InputMode scope, Command command) => Add(code, KeyMods.None, scope, command);

        Key(Vk.Space, media, Command.PlayPause);
        Key(Vk.Space, photo, Command.Slideshow);

        Key(Vk.Left, media, Command.SeekBack);
        Key(Vk.Right, media, Command.SeekForward);
        Add(Vk.Left, shift, media, Command.SeekBackLong);
        Add(Vk.Right, shift, media, Command.SeekForwardLong);
        Key(Vk.Left, photo, Command.PreviousFile);
        Key(Vk.Right, photo, Command.NextFile);
        Key(Vk.OemComma, media, Command.FrameBack);
        Key(Vk.OemPeriod, media, Command.FrameForward);
        Key(Vk.OemComma, photo, Command.FrameBack);
        Key(Vk.OemPeriod, photo, Command.FrameForward);
        Add('G', ctrl, media, Command.GoToTime);
        Key(Vk.OemOpenBracket, media, Command.SpeedDown);
        Key(Vk.OemCloseBracket, media, Command.SpeedUp);

        Key(Vk.PageUp, file, Command.PreviousFile);
        Key(Vk.PageDown, file, Command.NextFile);
        Add(Vk.PageUp, ctrl, file, Command.PreviousFolder);
        Add(Vk.PageDown, ctrl, file, Command.NextFolder);

        Key(Vk.Up, media, Command.VolumeUp);
        Key(Vk.Down, media, Command.VolumeDown);
        // the wheel zooms everywhere, as on a photo; Ctrl+wheel is the volume
        Add(Gesture.WheelUp, ctrl, media, Command.VolumeUp);
        Add(Gesture.WheelDown, ctrl, media, Command.VolumeDown);
        Key('M', media, Command.Mute);
        Key('V', media, Command.Subtitles);
        Key('B', media, Command.AudioTrack);
        Key('S', media, Command.Screenshot);
        Key('L', media, Command.AbLoop);
        Key('A', media, Command.AspectRatio);
        Key('R', media, Command.RotateVideo);
        Add('P', ctrl, media, Command.PictureInPicture);
        Add('T', ctrl, any, Command.AlwaysOnTop);

        Key(Vk.Up, photo, Command.ZoomIn);
        Key(Vk.Down, photo, Command.ZoomOut);
        Key(Gesture.WheelUp, file, Command.ZoomIn);
        Key(Gesture.WheelDown, file, Command.ZoomOut);
        Add(Gesture.WheelUp, ctrl, photo, Command.ZoomIn);
        Add(Gesture.WheelDown, ctrl, photo, Command.ZoomOut);
        Key(Vk.OemPlus, file, Command.ZoomIn);
        Add(Vk.OemPlus, shift, file, Command.ZoomIn);
        Key(Vk.Add, file, Command.ZoomIn);
        Key(Vk.OemMinus, file, Command.ZoomOut);
        Key(Vk.Subtract, file, Command.ZoomOut);
        Key('0', file, Command.ZoomFit);
        Key(Vk.NumPad0, file, Command.ZoomFit);
        Key('1', file, Command.Zoom100);
        Key(Vk.NumPad1, file, Command.Zoom100);
        Key('Z', media, Command.FitFill);
        Add(Vk.Left, alt, file, Command.PanLeft);
        Add(Vk.Right, alt, file, Command.PanRight);
        Add(Vk.Up, alt, file, Command.PanUp);
        Add(Vk.Down, alt, file, Command.PanDown);
        Key('P', photo, Command.PixelMode);

        Key(Vk.OemOpenBracket, photo, Command.RotateLeft);
        Key(Vk.OemCloseBracket, photo, Command.RotateRight);
        Key('L', photo, Command.RotateLeft);
        Key('R', photo, Command.RotateRight);
        Add('S', ctrl, photo, Command.SaveRotation);
        Key('I', photo, Command.Info);
        Add('B', ctrl, photo, Command.SetWallpaper);

        Key('F', file, Command.Fullscreen);
        Key(Vk.Enter, file, Command.Fullscreen);
        Key(Gesture.DoubleClick, photo, Command.Maximize);
        Key(Gesture.DoubleClick, media, Command.Fullscreen);
        Key(Vk.Escape, file, Command.ExitFullscreen);

        Key(Vk.Tab, file, Command.TogglePanel);
        Add(Vk.Tab, ctrl, file, Command.NextKind);
        Add(Vk.Tab, ctrl | shift, file, Command.PreviousKind);
        Add('F', ctrl, media, Command.FilterPanel);

        Add('C', ctrl, file, Command.CopyFile);
        Add('C', ctrl | shift, file, Command.CopyPicture);
        Key(Vk.Delete, file, Command.Delete);
        // no permanent delete: Shift+Del goes to the Recycle Bin too
        Add(Vk.Delete, shift, file, Command.Delete);
        Add('E', ctrl, file, Command.ShowInFolder);

        Add('O', ctrl, any, Command.OpenFile);
        Add('O', ctrl | shift, any, Command.OpenFolder);
        Add(Vk.OemComma, ctrl, any, Command.Settings);
        // the keyboard's media keys, last so menus show the plain keys
        Key(Vk.MediaPlayPause, media, Command.PlayPause);
        Key(Vk.MediaNext, file, Command.NextFile);
        Key(Vk.MediaPrevious, file, Command.PreviousFile);
        return list;
    }
}
