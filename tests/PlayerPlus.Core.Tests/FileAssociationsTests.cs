using Microsoft.Win32;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Setup;

namespace PlayerPlus.Core.Tests;

// a scratch key under HKCU stands in for HKCU itself
public sealed class FileAssociationsTests : IDisposable
{
    private const string Launcher = @"C:\Users\me\AppData\Local\Programs\Player+\PlayerPlus.exe";
    private const string Icons = @"C:\Users\me\AppData\Local\Programs\Player+\Icons";
    private readonly string name = @"Software\PlayerPlusTests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey root;

    public FileAssociationsTests() => root = Registry.CurrentUser.CreateSubKey(name);

    public void Dispose()
    {
        root.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(name, throwOnMissingSubKey: false);
        bool empty;
        using (var parent = Registry.CurrentUser.OpenSubKey(@"Software\PlayerPlusTests")) empty = parent is { SubKeyCount: 0 };
        if (empty) Registry.CurrentUser.DeleteSubKey(@"Software\PlayerPlusTests", throwOnMissingSubKey: false);
    }

    [Fact]
    public void Every_photo_video_and_audio_format_is_offered()
    {
        FileAssociations.Register(root, Launcher, Icons);

        foreach (var (ext, kind) in MediaFormats.Extensions)
        {
            using var openWith = root.OpenSubKey($@"Software\Classes\{ext}\OpenWithProgids");
            if (MediaFormats.IsPlayable(kind))
                Assert.NotNull(openWith?.GetValue(FileAssociations.ProgId(kind)));
            else
                Assert.Null(openWith);
        }
    }

    [Fact]
    public void Each_kind_opens_through_the_launcher_with_its_icon()
    {
        FileAssociations.Register(root, Launcher, Icons);

        using var video = root.OpenSubKey(@"Software\Classes\PlayerPlus.Video")!;
        Assert.Equal($"\"{Launcher}\" \"%1\"", video.OpenSubKey(@"shell\open\command")!.GetValue(""));
        Assert.Equal(Icons + @"\video.ico", video.OpenSubKey("DefaultIcon")!.GetValue(""));
    }

    [Fact]
    public void Default_apps_lists_the_player()
    {
        FileAssociations.Register(root, Launcher, Icons);

        using var registered = root.OpenSubKey(@"Software\RegisteredApplications")!;
        var caps = (string)registered.GetValue("Player+")!;
        using var files = root.OpenSubKey(caps + @"\FileAssociations")!;
        Assert.Equal("PlayerPlus.Photo", files.GetValue(".jpg"));
        Assert.Equal("PlayerPlus.Audio", files.GetValue(".flac"));
        Assert.Null(files.GetValue(".srt"));
    }

    [Fact]
    public void Folders_get_play_in_player()
    {
        FileAssociations.Register(root, Launcher, Icons);

        using var verb = root.OpenSubKey(@"Software\Classes\Directory\shell\PlayerPlus.play")!;
        Assert.Equal("Play in Player+", verb.GetValue("MUIVerb"));
        Assert.Equal($"\"{Launcher}\" \"%1\"", verb.OpenSubKey("command")!.GetValue(""));
    }

    [Fact]
    public void Registered_only_for_the_same_launcher()
    {
        Assert.False(FileAssociations.IsRegistered(root, Launcher));
        FileAssociations.Register(root, Launcher, Icons);

        Assert.True(FileAssociations.IsRegistered(root, Launcher));
        Assert.False(FileAssociations.IsRegistered(root, @"E:\dev\PlayerPlus.exe"));
    }

    [Fact]
    public void Unregister_removes_ours_and_keeps_other_apps()
    {
        using (var other = root.CreateSubKey(@"Software\Classes\.mp4\OpenWithProgids")) other.SetValue("VLC.mp4", "");
        using (var apps = root.CreateSubKey(@"Software\RegisteredApplications")) apps.SetValue("VLC", @"Software\VLC\Capabilities");
        FileAssociations.Register(root, Launcher, Icons);

        FileAssociations.Unregister(root, "PlayerPlus.exe");

        Assert.False(FileAssociations.IsRegistered(root, Launcher));
        using var mp4 = root.OpenSubKey(@"Software\Classes\.mp4\OpenWithProgids")!;
        Assert.Equal(["VLC.mp4"], mp4.GetValueNames());
        Assert.Null(root.OpenSubKey(@"Software\Classes\PlayerPlus.Photo"));
        Assert.Null(root.OpenSubKey(@"Software\Classes\Applications\PlayerPlus.exe"));
        Assert.Null(root.OpenSubKey(@"Software\Classes\Directory\shell\PlayerPlus.play"));
        Assert.Null(root.OpenSubKey(@"Software\PlayerPlus"));
        using var apps2 = root.OpenSubKey(@"Software\RegisteredApplications")!;
        Assert.Equal(["VLC"], apps2.GetValueNames());
    }

    [Fact]
    public void Unregister_twice_is_harmless()
    {
        FileAssociations.Unregister(root, "PlayerPlus.exe");
        FileAssociations.Unregister(root, "PlayerPlus.exe");
    }
}
