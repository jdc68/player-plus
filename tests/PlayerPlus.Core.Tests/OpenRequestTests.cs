using System.Text;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.Core.Tests;

public class OpenRequestTests
{
    [Fact]
    public void Round_trip_keeps_everything()
    {
        var request = new OpenRequest("open", @"C:\Фото", [@"a ""b"".jpg", @"C:\x\y.mp4", "--flag", "tab\there"], 133_000_000_000_000_000);

        var bytes = request.ToUtf8();
        var parsed = OpenRequest.Parse(bytes);

        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.NotNull(parsed);
        Assert.Equal(request.Command, parsed.Command);
        Assert.Equal(request.WorkingDirectory, parsed.WorkingDirectory);
        Assert.Equal(request.Args, parsed.Args);
        Assert.Equal(request.ClientStartedAt, parsed.ClientStartedAt);
    }

    [Fact]
    public void Parses_what_the_native_client_writes()
    {
        var line = "{\"v\":1,\"cmd\":\"open\",\"cwd\":\"C:\\\\Users\\\\u\",\"args\":[\"photo.jpg\",\"\\u001f\"],\"t\":42,\"t_main\":50,\"t_pipe\":61}\n";

        var parsed = OpenRequest.Parse(Encoding.UTF8.GetBytes(line));

        Assert.NotNull(parsed);
        Assert.Equal(@"C:\Users\u", parsed.WorkingDirectory);
        Assert.Equal(["photo.jpg", "\u001f"], parsed.Args);
        Assert.Equal(42, parsed.ClientStartedAt);
        Assert.Equal((50, 61), (parsed.ClientEnteredAt, parsed.ClientConnectedAt));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{\"v\":2,\"cmd\":\"open\"}")]
    [InlineData("{\"cmd\":\"open\"}")]
    public void Rejects_bad_input(string line)
    {
        Assert.Null(OpenRequest.Parse(Encoding.UTF8.GetBytes(line)));
    }

    [Fact]
    public void Files_skip_flags_and_resolve_against_the_working_directory()
    {
        var request = new OpenRequest("open", @"C:\Videos", ["clip.mp4", "--background", @"..\Photos\a.jpg", @"D:\b.png"], 0);

        Assert.Equal([@"C:\Videos\clip.mp4", @"C:\Photos\a.jpg", @"D:\b.png"], request.Files);
    }

    [Fact]
    public void Quoted_folder_with_trailing_backslash_gets_it_back()
    {
        var request = new OpenRequest("open", @"C:\", [@"E:\Photos"" ", @"E:""", @"D:\x.jpg"], 0);

        Assert.Equal([@"E:\Photos\", @"E:\", @"D:\x.jpg"], request.Files);
    }

    [Fact]
    public void Flags_ignore_case()
    {
        var request = new OpenRequest("open", @"C:\", ["--Background", "a.jpg"], 0);

        Assert.True(request.HasFlag("--background"));
        Assert.False(request.HasFlag("--exit"));
    }

    [Theory]
    [InlineData(null, @"Local\PlayerPlus", "PlayerPlus.3")]
    [InlineData("  ", @"Local\PlayerPlus", "PlayerPlus.3")]
    [InlineData(" perf\t", @"Local\PlayerPlus.perf", "PlayerPlus.3.perf")]
    public void Instance_names_follow_the_profile(string? profile, string mutex, string pipe)
    {
        Assert.Equal(mutex, InstanceNames.Mutex(profile));
        Assert.Equal(pipe, InstanceNames.Pipe(3, profile));
    }

    [Fact]
    public void Blank_args_and_flags_are_not_files()
    {
        var request = new OpenRequest("open", @"C:\Users\u", ["", "  ", "--subfolders", "a.jpg"], 0);
        Assert.Equal([@"C:\Users\u\a.jpg"], request.Files);
        Assert.True(request.HasFlag(OpenRequest.SubfoldersFlag));
    }
}
