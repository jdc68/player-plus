using PlayerPlus.Core.Folders;
using PlayerPlus.Core.Formats;

namespace PlayerPlus.Core.Tests;

public sealed class FolderKindsTests
{
    private static readonly FolderEntry[] Mixed =
    [
        new(@"C:\f\1.jpg", MediaKind.Photo),
        new(@"C:\f\2.mp4", MediaKind.Video),
        new(@"C:\f\3.jpg", MediaKind.Photo),
        new(@"C:\f\4.mp3", MediaKind.Audio),
        new(@"C:\f\5.mkv", MediaKind.Video),
        new(@"C:\f\6.png", MediaKind.Photo),
    ];

    [Fact]
    public void Counts_only_kinds_that_are_there_in_switcher_order()
    {
        Assert.Equal([(MediaKind.Photo, 3), (MediaKind.Video, 2), (MediaKind.Audio, 1)], FolderKinds.Count(Mixed));
        Assert.Equal([(MediaKind.Video, 1)], FolderKinds.Count([new(@"C:\f\a.mp4", MediaKind.Video)]));
        Assert.Empty(FolderKinds.Count([]));
    }

    [Theory]
    [InlineData(0, 1, MediaKind.Photo, 2)]
    [InlineData(2, 1, MediaKind.Photo, 5)]
    [InlineData(5, 1, MediaKind.Photo, -1)]
    [InlineData(5, -1, MediaKind.Photo, 2)]
    [InlineData(1, 1, MediaKind.Video, 4)]
    [InlineData(4, -1, MediaKind.Video, 1)]
    [InlineData(1, -1, MediaKind.Video, -1)]
    [InlineData(3, 1, MediaKind.Audio, -1)]
    [InlineData(-1, 1, MediaKind.Video, 1)]
    [InlineData(-1, -1, MediaKind.Photo, 5)]
    public void Steps_skip_other_kinds(int from, int step, MediaKind kind, int expected)
    {
        Assert.Equal(expected, FolderKinds.Step(Mixed, from, step, kind));
    }

    [Fact]
    public void Place_counts_within_the_kind()
    {
        Assert.Equal((2, 3), FolderKinds.Place(Mixed, @"C:\F\3.JPG", MediaKind.Photo));
        Assert.Equal((2, 2), FolderKinds.Place(Mixed, @"C:\f\5.mkv", MediaKind.Video));
        Assert.Equal((0, 3), FolderKinds.Place(Mixed, @"C:\f\gone.jpg", MediaKind.Photo));
    }

    [Fact]
    public void Next_kind_goes_round_the_present_ones()
    {
        var present = FolderKinds.Count(Mixed);
        Assert.Equal(MediaKind.Video, FolderKinds.Next(present, MediaKind.Photo, 1));
        Assert.Equal(MediaKind.Photo, FolderKinds.Next(present, MediaKind.Audio, 1));
        Assert.Equal(MediaKind.Audio, FolderKinds.Next(present, MediaKind.Photo, -1));
        Assert.Equal(MediaKind.Photo, FolderKinds.Next([(MediaKind.Photo, 2), (MediaKind.Audio, 1)], MediaKind.Audio, 1));
        Assert.Null(FolderKinds.Next([(MediaKind.Photo, 2)], MediaKind.Photo, 1));
    }

    [Fact]
    public void Memory_keeps_a_file_per_folder_and_kind()
    {
        var memory = new KindMemory();
        memory.Remember(@"C:\f", MediaKind.Photo, @"C:\f\3.jpg");
        memory.Remember(@"C:\f", MediaKind.Video, @"C:\f\5.mkv");
        memory.Remember(@"C:\g", MediaKind.Photo, @"C:\g\x.jpg");
        memory.Remember(@"C:\f", MediaKind.Photo, @"C:\f\6.png");

        Assert.Equal(@"C:\f\6.png", memory.Recall(@"c:\F\", MediaKind.Photo));
        Assert.Equal(@"C:\f\5.mkv", memory.Recall(@"C:\f", MediaKind.Video));
        Assert.Equal(@"C:\g\x.jpg", memory.Recall(@"C:\g", MediaKind.Photo));
        Assert.Null(memory.Recall(@"C:\f", MediaKind.Audio));
    }
}
