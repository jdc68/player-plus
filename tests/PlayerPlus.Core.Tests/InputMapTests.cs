using PlayerPlus.Core.Input;

namespace PlayerPlus.Core.Tests;

public class InputMapTests
{
    private static readonly InputMode[] Scopes = [InputMode.Empty, InputMode.Photo, InputMode.Media];

    [Fact]
    public void No_gesture_means_two_things_in_one_scope()
    {
        var conflicts = InputMap.Bindings
            .SelectMany(b => Scopes.Where(s => b.Scope.HasFlag(s)).Select(s => (b.Gesture, Scope: s, b.Command)))
            .GroupBy(x => (x.Gesture, x.Scope))
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key.Gesture} in {g.Key.Scope}: {string.Join(", ", g.Select(x => x.Command))}")
            .ToList();
        Assert.Empty(conflicts);
    }

    [Fact]
    public void Every_command_has_a_gesture()
    {
        var bound = InputMap.Bindings.Select(b => b.Command).ToHashSet();
        var missing = Enum.GetValues<Command>().Where(c => c != Command.None && !bound.Contains(c));
        Assert.Empty(missing);
    }

    [Fact]
    public void System_and_text_editing_keys_stay_free()
    {
        Gesture[] reserved =
        [
            new(Vk.F4, KeyMods.Alt), new(Vk.Space, KeyMods.Alt), new(Vk.Tab, KeyMods.Alt), new(Vk.Escape, KeyMods.Ctrl),
            new('A', KeyMods.Ctrl), new('X', KeyMods.Ctrl), new('V', KeyMods.Ctrl), new('Z', KeyMods.Ctrl),
        ];
        Assert.DoesNotContain(InputMap.Bindings, b => reserved.Contains(b.Gesture));
    }

    [Fact]
    public void Nothing_binds_a_scope_that_does_not_exist()
    {
        Assert.All(InputMap.Bindings, b => Assert.True(b.Scope != 0 && (b.Scope & ~InputMode.Any) == 0));
    }

    [Theory]
    [InlineData(Vk.Space, KeyMods.None, InputMode.Media, Command.PlayPause)]
    [InlineData(Vk.Space, KeyMods.None, InputMode.Photo, Command.Slideshow)]
    [InlineData(Vk.Left, KeyMods.None, InputMode.Media, Command.SeekBack)]
    [InlineData(Vk.Left, KeyMods.None, InputMode.Photo, Command.PreviousFile)]
    [InlineData(Vk.Right, KeyMods.Shift, InputMode.Media, Command.SeekForwardLong)]
    [InlineData(Vk.PageDown, KeyMods.None, InputMode.Photo, Command.NextFile)]
    [InlineData(Vk.PageDown, KeyMods.None, InputMode.Media, Command.NextFile)]
    [InlineData(Vk.PageUp, KeyMods.Ctrl, InputMode.Media, Command.PreviousFolder)]
    [InlineData(Vk.Up, KeyMods.None, InputMode.Media, Command.VolumeUp)]
    [InlineData('M', KeyMods.None, InputMode.Media, Command.Mute)]
    [InlineData(Vk.Tab, KeyMods.Ctrl, InputMode.Photo, Command.NextKind)]
    [InlineData(Vk.Tab, KeyMods.Ctrl | KeyMods.Shift, InputMode.Media, Command.PreviousKind)]
    [InlineData(Vk.Up, KeyMods.None, InputMode.Photo, Command.ZoomIn)]
    [InlineData(Gesture.WheelDown, KeyMods.None, InputMode.Media, Command.ZoomOut)]
    [InlineData(Gesture.WheelDown, KeyMods.Ctrl, InputMode.Media, Command.VolumeDown)]
    [InlineData(Gesture.WheelUp, KeyMods.Ctrl, InputMode.Media, Command.VolumeUp)]
    [InlineData(Gesture.WheelDown, KeyMods.None, InputMode.Photo, Command.ZoomOut)]
    [InlineData(Gesture.WheelUp, KeyMods.Ctrl, InputMode.Photo, Command.ZoomIn)]
    [InlineData(Vk.OemPlus, KeyMods.Shift, InputMode.Photo, Command.ZoomIn)]
    [InlineData('Z', KeyMods.None, InputMode.Media, Command.FitFill)]
    [InlineData(Vk.Left, KeyMods.Alt, InputMode.Photo, Command.PanLeft)]
    [InlineData(Vk.OemOpenBracket, KeyMods.None, InputMode.Media, Command.SpeedDown)]
    [InlineData(Vk.OemOpenBracket, KeyMods.None, InputMode.Photo, Command.RotateLeft)]
    [InlineData(Vk.OemPeriod, KeyMods.None, InputMode.Media, Command.FrameForward)]
    [InlineData('F', KeyMods.None, InputMode.Photo, Command.Fullscreen)]
    [InlineData(Vk.Enter, KeyMods.None, InputMode.Media, Command.Fullscreen)]
    [InlineData(Gesture.DoubleClick, KeyMods.None, InputMode.Photo, Command.Maximize)]
    [InlineData(Gesture.DoubleClick, KeyMods.None, InputMode.Media, Command.Fullscreen)]
    [InlineData(Vk.Escape, KeyMods.None, InputMode.Media, Command.ExitFullscreen)]
    [InlineData('I', KeyMods.None, InputMode.Photo, Command.Info)]
    [InlineData('I', KeyMods.None, InputMode.Media, Command.Info)]
    [InlineData('B', KeyMods.Ctrl, InputMode.Photo, Command.SetWallpaper)]
    [InlineData('V', KeyMods.None, InputMode.Media, Command.Subtitles)]
    [InlineData('B', KeyMods.None, InputMode.Media, Command.AudioTrack)]
    [InlineData('0', KeyMods.None, InputMode.Photo, Command.ZoomFit)]
    [InlineData('1', KeyMods.None, InputMode.Media, Command.Zoom100)]
    [InlineData(Vk.Tab, KeyMods.None, InputMode.Photo, Command.TogglePanel)]
    [InlineData('C', KeyMods.Ctrl, InputMode.Photo, Command.CopyFile)]
    [InlineData('C', KeyMods.Ctrl | KeyMods.Shift, InputMode.Media, Command.CopyPicture)]
    [InlineData(Vk.Delete, KeyMods.Shift, InputMode.Photo, Command.Delete)]
    [InlineData('E', KeyMods.Ctrl, InputMode.Media, Command.ShowInFolder)]
    [InlineData('O', KeyMods.Ctrl, InputMode.Empty, Command.OpenFile)]
    [InlineData('O', KeyMods.Ctrl | KeyMods.Shift, InputMode.Photo, Command.OpenFolder)]
    [InlineData(Vk.OemComma, KeyMods.Ctrl, InputMode.Empty, Command.Settings)]
    [InlineData(Vk.MediaPlayPause, KeyMods.None, InputMode.Media, Command.PlayPause)]
    [InlineData(Vk.MediaNext, KeyMods.None, InputMode.Media, Command.NextFile)]
    [InlineData(Vk.MediaPrevious, KeyMods.None, InputMode.Photo, Command.PreviousFile)]
    public void Table_4_8(int code, KeyMods mods, InputMode scope, Command command)
    {
        Assert.Equal(command, InputMap.Find(new Gesture(code, mods), scope));
    }

    [Theory]
    [InlineData(Vk.Space, KeyMods.None, InputMode.Empty)]
    [InlineData('Z', KeyMods.None, InputMode.Photo)]
    [InlineData(Vk.Delete, KeyMods.None, InputMode.Empty)]
    [InlineData('Q', KeyMods.None, InputMode.Media)]
    public void Unbound_gives_none(int code, KeyMods mods, InputMode scope)
    {
        Assert.Equal(Command.None, InputMap.Find(new Gesture(code, mods), scope));
    }

    [Theory]
    [InlineData(Command.CopyFile, "Ctrl+C")]
    [InlineData(Command.Delete, "Del")]
    [InlineData(Command.TogglePanel, "Tab")]
    [InlineData(Command.Settings, "Ctrl+,")]
    [InlineData(Command.OpenFolder, "Ctrl+Shift+O")]
    [InlineData(Command.Fullscreen, "F")]
    [InlineData(Command.None, "")]
    public void Shortcut_text_for_menus(Command command, string text)
    {
        Assert.Equal(text, InputMap.ShortcutFor(command));
    }

    [Fact]
    public void Gestures_read_like_shortcuts()
    {
        Assert.Equal("Ctrl+Shift+O", new Gesture('O', KeyMods.Ctrl | KeyMods.Shift).ToString());
        Assert.Equal("Ctrl+Wheel up", new Gesture(Gesture.WheelUp, KeyMods.Ctrl).ToString());
        Assert.Equal("Alt+Left", new Gesture(Vk.Left, KeyMods.Alt).ToString());
    }
}
