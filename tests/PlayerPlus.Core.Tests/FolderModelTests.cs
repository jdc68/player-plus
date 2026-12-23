using System.Diagnostics;
using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;
using Xunit.Abstractions;

namespace PlayerPlus.Core.Tests;

public sealed class FolderModelTests(ITestOutputHelper output) : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("pp-folder-").FullName;

    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public async Task Media_files_in_Explorer_order()
    {
        Touch("10.jpg", "2.jpg", "1.jpg", "img 10.png", "Img 1.png", "img 2.png", "b.mp4", "a.MP3", "notes.txt", "clip.srt");
        using var model = new FolderModel(root);
        await model.LoadAsync();

        Assert.True(model.IsLoaded);
        Assert.Equal(["1.jpg", "2.jpg", "10.jpg", "a.MP3", "b.mp4", "Img 1.png", "img 2.png", "img 10.png"], Names(model));
    }

    [Fact]
    public async Task List_keeps_the_order_it_was_given()
    {
        Touch("1.mp4", "2.mp4", "3.mp4", "x.jpg", "new.mp4");
        string At(string name) => Path.Combine(root, name);
        using var model = new FolderModel([At("3.mp4"), At("x.jpg"), At("notes.txt"), At("1.mp4"), At("2.mp4"), At("3.mp4")], root, "Clips");
        await model.LoadAsync();

        Assert.True(model is { IsList: true, IsLoaded: true, Title: "Clips" });
        Assert.Equal(["3.mp4", "x.jpg", "1.mp4", "2.mp4"], Names(model));
        Assert.Equal([1, 2, 3, 4], model.Items.Select(e => e.Index));

        // back from the Recycle Bin a file takes its old place, a stranger doesn't come in
        File.Move(At("1.mp4"), At("1.bak"));
        await Until(() => Names(model).SequenceEqual(["3.mp4", "x.jpg", "2.mp4"]));
        Touch("other.mp4");
        File.Copy(At("1.bak"), At("1.mp4"));
        await Until(() => Names(model).SequenceEqual(["3.mp4", "x.jpg", "1.mp4", "2.mp4"]));
        File.Move(At("3.mp4"), At("zzz.mp4"));
        await Until(() => Names(model).SequenceEqual(["zzz.mp4", "x.jpg", "1.mp4", "2.mp4"]));
        model.Forget([At("x.jpg")]);
        Assert.Equal(["zzz.mp4", "1.mp4", "2.mp4"], Names(model));
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++) await Task.Delay(50);
        Assert.True(done());
    }

    [Fact]
    public async Task Filter_keeps_one_kind()
    {
        Touch("a.jpg", "b.mp4", "c.flac", "d.png", "e.mkv");
        using var model = new FolderModel(root);
        await model.LoadAsync();

        model.Filter = MediaKind.Photo;
        Assert.Equal(["a.jpg", "d.png"], Names(model));
        model.Filter = MediaKind.Video;
        Assert.Equal(["b.mp4", "e.mkv"], Names(model));
        model.Filter = MediaKind.Audio;
        Assert.Equal(["c.flac"], Names(model));
        Assert.Equal(5, model.AllItems.Count);
        model.Filter = null;
        Assert.Equal(5, model.Items.Count);
        Assert.Equal(3, model.IndexOf(Path.Combine(root, "D.PNG")));
    }

    [Fact]
    public async Task Name_filter_works_with_the_kind_filter()
    {
        Touch("Beach 1.jpg", "beach.mp4", "city.jpg", "BEACH 2.png");
        using var model = new FolderModel(root);
        await model.LoadAsync();

        model.NameFilter = "beach";
        Assert.Equal(["Beach 1.jpg", "BEACH 2.png", "beach.mp4"], Names(model));
        model.Filter = MediaKind.Photo;
        Assert.Equal(["Beach 1.jpg", "BEACH 2.png"], Names(model));
        model.NameFilter = "";
        Assert.Equal(["Beach 1.jpg", "BEACH 2.png", "city.jpg"], Names(model));
    }

    [Theory]
    [InlineData("clip 1.mp4|IMG_1.jpg|IMG_2.jpg|song.flac", "IMG_1.jpg")]
    [InlineData("a.mp4|b.mkv|c.jpg", "a.mp4")]
    [InlineData("b.mp4|a.jpg", "a.jpg")]
    [InlineData("x.flac", "x.flac")]
    public async Task Folder_opens_on_its_main_kind(string files, string expected)
    {
        Touch(files.Split('|'));
        using var model = new FolderModel(root);
        await model.LoadAsync();

        Assert.Equal(expected, MediaFolder.FirstToOpen(model.Items)?.Name);
    }

    [Fact]
    public async Task Hidden_files_are_skipped()
    {
        Touch("a.jpg", "b.jpg");
        File.SetAttributes(Path.Combine(root, "b.jpg"), FileAttributes.Hidden);
        using var model = new FolderModel(root);
        await model.LoadAsync();

        Assert.Equal(["a.jpg"], Names(model));
    }

    [Fact]
    public async Task Files_appear_and_disappear_live()
    {
        Touch("a.jpg");
        using var model = new FolderModel(root);
        await model.LoadAsync();

        Touch("b.mp4");
        await Eventually(() => Names(model).SequenceEqual(["a.jpg", "b.mp4"]));
        File.Delete(Path.Combine(root, "a.jpg"));
        await Eventually(() => Names(model).SequenceEqual(["b.mp4"]));
        File.Move(Path.Combine(root, "b.mp4"), Path.Combine(root, "b.txt"));
        await Eventually(() => model.Items.Count == 0);
        File.Move(Path.Combine(root, "b.txt"), Path.Combine(root, "c.png"));
        await Eventually(() => Names(model).SequenceEqual(["c.png"]));
    }

    [Fact]
    public async Task Recursive_takes_subfolders()
    {
        Touch("a.jpg", @"sub\b.jpg", @"sub\deeper\c.mp4");
        using (var flat = new FolderModel(root))
        {
            await flat.LoadAsync();
            Assert.Equal(["a.jpg"], Names(flat));
        }

        using var deep = new FolderModel(root, recursive: true);
        await deep.LoadAsync();
        Assert.Equal(["a.jpg", "b.jpg", "c.mp4"], Names(deep));

        Directory.Delete(Path.Combine(root, "sub"), true);
        await Eventually(() => Names(deep).SequenceEqual(["a.jpg"]));
    }

    [Fact]
    public void Sibling_skips_folders_without_media()
    {
        Touch(@"1\a.jpg", @"2\a.jpg", @"10\a.mp3", @"empty\notes.txt", @"zz\a.jpg");
        File.SetAttributes(Path.Combine(root, "zz"), FileAttributes.Directory | FileAttributes.Hidden);

        Assert.Equal(Path.Combine(root, "10"), MediaFolder.Sibling(Path.Combine(root, "2"), 1));
        Assert.Equal(Path.Combine(root, "1"), MediaFolder.Sibling(Path.Combine(root, "2") + @"\", -1));
        Assert.Null(MediaFolder.Sibling(Path.Combine(root, "1"), -1));
        Assert.Null(MediaFolder.Sibling(Path.Combine(root, "10"), 1));
    }

    [Fact]
    public async Task Ten_thousand_files()
    {
        for (var i = 0; i < 10_000; i++)
            File.Create(Path.Combine(root, $"IMG_{i}.jpg")).Dispose();

        using var model = new FolderModel(root);
        var clock = Stopwatch.StartNew();
        var first = TimeSpan.Zero;
        model.Changed += (_, _) =>
        {
            if (first == TimeSpan.Zero) first = clock.Elapsed;
        };
        await model.LoadAsync();
        output.WriteLine($"first rows {first.TotalMilliseconds:F1} ms, all {clock.Elapsed.TotalMilliseconds:F1} ms");

        Assert.Equal(10_000, model.Items.Count);
        Assert.Equal("IMG_0.jpg", model.Items[0].Name);
        Assert.Equal("IMG_9.jpg", model.Items[9].Name);
        Assert.Equal("IMG_10.jpg", model.Items[10].Name);
        Assert.Equal("IMG_9999.jpg", model.Items[^1].Name);
    }

    [Fact]
    public void Entries_equal_regardless_of_index()
    {
        var a = new FolderEntry("x.jpg", MediaKind.Photo) { Index = 1 };
        var b = new FolderEntry("x.jpg", MediaKind.Photo) { Index = 7 };

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public async Task Indices_are_sequential_1_to_N()
    {
        Touch("a.jpg", "b.mp4", "c.flac", "d.png", "e.mkv");
        using var model = new FolderModel(root);
        await model.LoadAsync();

        Assert.Equal(Enumerable.Range(1, model.Items.Count), Indices(model));
    }

    [Fact]
    public async Task Filter_resets_indices()
    {
        Touch("a.jpg", "b.mp4", "c.flac", "d.png", "e.mkv");
        using var model = new FolderModel(root);
        await model.LoadAsync();

        model.Filter = MediaKind.Photo;
        Assert.Equal(2, model.Items.Count);
        Assert.Equal(Enumerable.Range(1, model.Items.Count), Indices(model));

        model.Filter = MediaKind.Audio;
        Assert.Single(model.Items);
        Assert.Equal(Enumerable.Range(1, model.Items.Count), Indices(model));
    }

    [Fact]
    public async Task Name_filter_resets_indices()
    {
        Touch("Beach 1.jpg", "beach.mp4", "city.jpg", "BEACH 2.png");
        using var model = new FolderModel(root);
        await model.LoadAsync();

        model.NameFilter = "beach";
        Assert.Equal(3, model.Items.Count);
        Assert.Equal(Enumerable.Range(1, model.Items.Count), Indices(model));

        model.NameFilter = "";
        Assert.Equal(4, model.Items.Count);
        Assert.Equal(Enumerable.Range(1, model.Items.Count), Indices(model));
    }

    [Fact]
    public async Task Merge_keeps_sequential_indices()
    {
        Touch("a.jpg", "c.mp4");
        using var model = new FolderModel(root);
        await model.LoadAsync();

        Assert.Equal(Enumerable.Range(1, model.Items.Count), Indices(model));

        Touch("b.png");
        await Eventually(() => model.Items.Count == 3);
        Assert.Equal(Enumerable.Range(1, model.Items.Count), Indices(model));
    }

    private static int[] Indices(FolderModel model) => model.Items.Select(e => e.Index).ToArray();

    private void Touch(params string[] names)
    {
        foreach (var name in names)
        {
            var path = Path.Combine(root, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, []);
        }
    }

    private static string[] Names(FolderModel model) => model.Items.Select(e => e.Name).ToArray();

    private static async Task Eventually(Func<bool> condition)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(5); await Task.Delay(20))
        {
            if (condition()) return;
        }
        Assert.Fail("condition not met in 5 s");
    }
}
