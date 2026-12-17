using PlayerPlus.Core.Playback;

namespace PlayerPlus.Core.Tests;

public sealed class PositionStoreTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);
    private readonly string dir = Path.Combine(Path.GetTempPath(), "pp-positions-" + Guid.NewGuid().ToString("N"));

    private string File => Path.Combine(dir, "positions.json");

    public void Dispose()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Long_video_comes_back_after_a_save()
    {
        var store = PositionStore.Load(File);
        store.Remember(@"C:\Films\Movie.mkv", 754.5, 6000, Now);
        store.Save();

        var read = PositionStore.Load(File);
        Assert.Equal(754.5, read.Find(@"c:\films\movie.MKV"));
        Assert.False(System.IO.File.Exists(File + ".tmp"));
    }

    [Theory]
    [InlineData(120, 299)]
    [InlineData(5, 6000)]
    [InlineData(5980, 6000)]
    public void Short_file_start_and_end_are_not_kept(double position, double duration)
    {
        var store = PositionStore.Load(File);
        store.Remember("a.mkv", position, duration, Now);
        Assert.Null(store.Find("a.mkv"));
        Assert.False(store.IsDirty);
    }

    [Fact]
    public void Watching_to_the_end_forgets_the_place()
    {
        var store = PositionStore.Load(File);
        store.Remember("a.mkv", 600, 6000, Now);
        store.Remember("a.mkv", 5990, 6000, Now.AddMinutes(90));
        Assert.Null(store.Find("a.mkv"));
        Assert.True(store.IsDirty);
    }

    [Fact]
    public void Newest_place_wins_and_the_list_has_a_limit()
    {
        var store = PositionStore.Load(File);
        for (var i = 0; i < PositionStore.MaxEntries + 5; i++) store.Remember($"{i}.mkv", 100 + i, 6000, Now.AddSeconds(i));
        store.Remember("7.mkv", 900, 6000, Now.AddDays(1));
        Assert.Equal(PositionStore.MaxEntries, store.Count);
        Assert.Equal(900, store.Find("7.mkv"));
        Assert.Null(store.Find("0.mkv"));
        Assert.Equal(100 + PositionStore.MaxEntries + 4, store.Find($"{PositionStore.MaxEntries + 4}.mkv"));
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    public void Broken_file_gives_an_empty_list(string text)
    {
        Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(File, text);
        Assert.Equal(0, PositionStore.Load(File).Count);
    }
}
