using PlayerPlus.Core.Recent;

namespace PlayerPlus.Core.Tests;

public sealed class RecentListTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
    private readonly string dir = Path.Combine(Path.GetTempPath(), "pp-recent-" + Guid.NewGuid().ToString("N"));

    private string File => Path.Combine(dir, "recent.json");

    public void Dispose()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Missing_file_is_empty()
    {
        Assert.Empty(RecentList.Load(File).Entries);
    }

    [Fact]
    public void Latest_folder_comes_first_and_keeps_its_last_file()
    {
        var list = RecentList.Load(File);
        list.Touch(@"E:\A", @"E:\A\1.jpg", false, T0);
        list.Touch(@"E:\B", @"E:\B\x.mp4", true, T0.AddMinutes(1));
        list.Touch(@"E:\A\", @"E:\A\2.jpg", false, T0.AddMinutes(2));

        Assert.Equal([@"E:\A", @"E:\B"], list.Entries.Select(e => e.Folder));
        Assert.Equal(@"E:\A\2.jpg", list.Find(@"e:\a")!.LastFile);
        Assert.True(list.Find(@"E:\B")!.Subfolders);
    }

    [Fact]
    public void Drive_root_is_one_entry()
    {
        var list = RecentList.Load(File);
        list.Touch(@"E:\", null, false, T0);
        list.Touch(@"E:\", @"E:\a.jpg", false, T0);
        Assert.Single(list.Entries);
        Assert.Equal(@"E:\", list.Entries[0].Folder);
    }

    [Fact]
    public void Saved_list_comes_back()
    {
        var list = RecentList.Load(File);
        list.Touch(@"E:\A", @"E:\A\1.jpg", true, T0);
        list.Touch(@"E:\B", null, false, T0.AddMinutes(1));
        list.Save();
        Assert.False(list.IsDirty);

        var back = RecentList.Load(File);
        Assert.Equal(list.Entries, back.Entries);
    }

    [Fact]
    public void List_is_capped()
    {
        var list = RecentList.Load(File);
        for (var i = 0; i < RecentList.MaxEntries + 20; i++) list.Touch($@"E:\{i}", null, false, T0.AddSeconds(i));
        Assert.Equal(RecentList.MaxEntries, list.Entries.Count);
        Assert.Equal($@"E:\{RecentList.MaxEntries + 19}", list.Entries[0].Folder);
    }

    [Fact]
    public void Remove_and_clear()
    {
        var list = RecentList.Load(File);
        list.Touch(@"E:\A", null, false, T0);
        list.Touch(@"E:\B", null, false, T0);
        list.Remove(@"E:\A");
        Assert.Equal([@"E:\B"], list.Entries.Select(e => e.Folder));
        list.Clear();
        Assert.Empty(list.Entries);
        Assert.True(list.IsDirty);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("null")]
    [InlineData("""{ "entries": [ { "folder": null }, { "folder": "E:\\A" }, { "folder": "e:\\a\\" } ] }""")]
    public void Broken_or_odd_file_is_cleaned(string text)
    {
        Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(File, text);
        var list = RecentList.Load(File);
        Assert.True(list.Entries.Count <= 1);
    }
}
