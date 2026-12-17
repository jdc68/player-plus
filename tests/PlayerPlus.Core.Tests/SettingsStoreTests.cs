using PlayerPlus.Core.Settings;

namespace PlayerPlus.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "pp-settings-" + Guid.NewGuid().ToString("N"));

    private string File => Path.Combine(dir, "sub", "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        var s = SettingsStore.Load(File).Current;
        Assert.True(s.KeepRunning);
        Assert.True(s.ShowPanel);
        Assert.False(s.PinOnTop);
        Assert.False(s.IncludeSubfolders);
        Assert.Equal(300, s.PhotoCacheMb);
        Assert.Equal(TimeSpan.FromSeconds(3), s.SlideshowInterval);
    }

    [Fact]
    public void Saved_values_come_back()
    {
        var store = SettingsStore.Load(File);
        store.Current.KeepRunning = false;
        store.Current.ShowPanel = false;
        store.Current.PinOnTop = true;
        store.Current.IncludeSubfolders = true;
        store.Current.PhotoCacheMb = 500;
        store.Current.SlideshowSeconds = 10;
        store.Save();

        var s = SettingsStore.Load(File).Current;
        Assert.False(s.KeepRunning);
        Assert.False(s.ShowPanel);
        Assert.True(s.PinOnTop);
        Assert.True(s.IncludeSubfolders);
        Assert.Equal(500, s.PhotoCacheMb);
        Assert.Equal(10, s.SlideshowSeconds);
        Assert.False(System.IO.File.Exists(File + ".tmp"));
    }

    [Fact]
    public void File_is_readable_json()
    {
        var store = SettingsStore.Load(File);
        store.Current.ShowPanel = false;
        store.Save();
        var text = System.IO.File.ReadAllText(File);
        Assert.Contains("\"showPanel\": false", text);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    public void Broken_file_gives_defaults(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, text);
        Assert.True(SettingsStore.Load(File).Current.ShowPanel);
    }

    [Fact]
    public void Hand_edits_with_comments_and_unknown_keys_are_read()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, """
            {
              // from a newer version
              "someFutureKey": 5,
              "showPanel": false,
            }
            """);
        var s = SettingsStore.Load(File).Current;
        Assert.False(s.ShowPanel);
        Assert.True(s.KeepRunning);
    }
}
