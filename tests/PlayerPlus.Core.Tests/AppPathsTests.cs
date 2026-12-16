using PlayerPlus.Core;

namespace PlayerPlus.Core.Tests;

public class AppPathsTests
{
    private const string AppData = @"C:\Users\u\AppData\Roaming";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void No_profile_uses_the_root_folder(string? profile)
    {
        Assert.Equal(@"C:\Users\u\AppData\Roaming\PlayerPlus", AppPaths.ResolveDataFolder(AppData, profile));
    }

    [Fact]
    public void Profile_gets_its_own_folder()
    {
        Assert.Equal(@"C:\Users\u\AppData\Roaming\PlayerPlus\profiles\perf", AppPaths.ResolveDataFolder(AppData, " perf "));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    public void Bad_profile_name_is_rejected(string profile)
    {
        Assert.Throws<ArgumentException>(() => AppPaths.ResolveDataFolder(AppData, profile));
    }
}
