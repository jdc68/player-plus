using PlayerPlus.Core.Updates;

namespace PlayerPlus.Core.Tests;

public sealed class UpdateCheckTests
{
    private const string Release = """{"tag_name":"v0.2.0","html_url":"https://github.com/jdc68/player-plus/releases/tag/v0.2.0","draft":false}""";

    [Fact]
    public void Newer_release_is_offered_with_its_page()
    {
        var r = UpdateCheck.Read(Release, "0.1.7");

        Assert.Equal(UpdateState.Available, r.State);
        Assert.Equal("0.2.0", r.Latest);
        Assert.Equal("https://github.com/jdc68/player-plus/releases/tag/v0.2.0", r.Url);
    }

    [Theory]
    [InlineData("0.2.0")]
    [InlineData("0.2.1")]
    [InlineData("1.0.0")]
    public void Same_or_older_release_is_up_to_date(string current)
    {
        Assert.Equal(UpdateState.UpToDate, UpdateCheck.Read(Release, current).State);
    }

    [Fact]
    public void Versions_compare_as_numbers()
    {
        Assert.Equal(UpdateState.Available, UpdateCheck.Read("""{"tag_name":"v0.1.10"}""", "0.1.9").State);
    }

    [Theory]
    [InlineData("""{"tag_name":"nightly"}""")]
    [InlineData("""{"message":"Not Found"}""")]
    [InlineData("not json")]
    public void Odd_answer_fails(string json)
    {
        Assert.Equal(UpdateState.Failed, UpdateCheck.Read(json, "0.1.0").State);
    }

    [Theory]
    [InlineData("v0.1.2", "0.1.2")]
    [InlineData("0.1", "0.1.0")]
    [InlineData("V1.2.3-beta", "1.2.3")]
    [InlineData("0.1.2+abc123", "0.1.2")]
    public void Version_text_parses(string text, string expected)
    {
        Assert.Equal(Version.Parse(expected), UpdateCheck.ParseVersion(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    public void Not_a_version(string? text)
    {
        Assert.Null(UpdateCheck.ParseVersion(text));
    }
}
