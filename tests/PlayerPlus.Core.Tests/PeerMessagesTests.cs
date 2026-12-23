using System.Text;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.Core.Tests;

public class PeerMessagesTests
{
    private static OpenRequest? Parse(string line) => OpenRequest.Parse(Encoding.UTF8.GetBytes(line));

    [Fact]
    public void Open_list_keeps_order_selection_and_who_asked()
    {
        var r = Parse("""{"v":1,"cmd":"open-list","files":["C:\\b.mp4","C:\\a.mp4","rel.mp4"],"current":"C:\\a.mp4","selected":["C:\\a.mp4"],"title":"Clips","slideshow":true,"from":"ExplorerPlus.1.dev","sync":true,"reply":true}""")!;

        Assert.Equal(OpenRequest.OpenListCommand, r.Command);
        Assert.True(r.WantsReply);
        Assert.Equal([@"C:\b.mp4", @"C:\a.mp4"], r.List!.Files);
        Assert.Equal(@"C:\a.mp4", r.List.Current);
        Assert.Equal([@"C:\a.mp4"], r.List.Selected);
        Assert.Equal("Clips", r.List.Title);
        Assert.True(r.List is { Slideshow: true, Sync: true, From: "ExplorerPlus.1.dev" });
    }

    [Fact]
    public void Preview_without_files_moves_inside_the_list()
    {
        var r = Parse("""{"v":1,"cmd":"preview","current":"C:\\a.mp4","bounds":[-10,20,800,600]}""")!;

        Assert.Null(r.List!.Files);
        Assert.Equal([-10, 20, 800, 600], r.List.Bounds);
        Assert.False(r.WantsReply);
    }

    [Fact]
    public void Plain_open_has_no_list() => Assert.Null(Parse("""{"v":1,"cmd":"open","args":["a.jpg"]}""")!.List);

    [Theory]
    [InlineData("SomeoneElse.1")]
    [InlineData(@"ExplorerPlus.1\..\other")]
    public void Answers_go_only_to_explorer_plus(string pipe) =>
        Assert.Null(Parse($$"""{"v":1,"cmd":"open-list","files":[],"from":"{{pipe.Replace(@"\", @"\\")}}"}""")!.List!.From);

    [Theory]
    [InlineData("""{"v":1,"cmd":"open-list","files":[1]}""")]
    [InlineData("""{"v":1,"cmd":"preview","bounds":["a",1,2,3]}""")]
    public void Bad_fields_reject_the_message(string line) => Assert.Null(Parse(line));

    [Fact]
    public void Lines_for_explorer_plus()
    {
        Assert.Equal("ExplorerPlus.3", PeerMessages.DefaultPipe(3, null));
        Assert.Equal("ExplorerPlus.3.dev", PeerMessages.DefaultPipe(3, "dev"));
        Assert.Equal("{\"v\":1,\"cmd\":\"select-sync\",\"path\":\"C:\\\\a.jpg\"}\n", Encoding.UTF8.GetString(PeerMessages.SelectSync(@"C:\a.jpg")));
        Assert.Equal("{\"v\":1,\"cmd\":\"deleted\",\"items\":[{\"path\":\"C:\\\\a\",\"bin\":\"C:\\\\$R\"},{\"path\":\"C:\\\\b\"}]}\n",
            Encoding.UTF8.GetString(PeerMessages.Deleted([new(@"C:\a", @"C:\$R"), new(@"C:\b", null)])));
        Assert.Equal("{\"v\":1,\"ok\":false}\n", Encoding.UTF8.GetString(PeerMessages.Reply(false)));
    }
}
