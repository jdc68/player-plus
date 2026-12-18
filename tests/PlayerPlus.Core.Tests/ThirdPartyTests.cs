namespace PlayerPlus.Core.Tests;

public sealed class ThirdPartyTests
{
    [Fact]
    public void Libmpv_is_listed_with_its_file()
    {
        Assert.Contains(ThirdParty.Libraries, l => l.Files.Contains("libmpv-2.dll") && l.License.StartsWith("GPLv3"));
    }

    [Fact]
    public void Every_library_has_a_license_and_a_link()
    {
        Assert.All(ThirdParty.Libraries, l =>
        {
            Assert.False(string.IsNullOrWhiteSpace(l.License));
            Assert.StartsWith("https://", l.Url);
        });
    }
}
