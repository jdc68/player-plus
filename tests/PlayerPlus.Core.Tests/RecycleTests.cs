using PlayerPlus.Interop;

namespace PlayerPlus.Core.Tests;

public class RecycleTests
{
    [Fact]
    public void Recycle_tells_where_the_file_went()
    {
        var file = Path.Combine(Path.GetTempPath(), $"pp-recycle-{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "x");
        var gone = new List<(string Path, string? Bin)>();
        var ok = false;
        var sta = new Thread(() => ok = ShellFiles.Recycle(0, [file], gone));
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        sta.Join();

        Assert.True(ok);
        Assert.False(File.Exists(file));
        var (path, bin) = Assert.Single(gone);
        Assert.Equal(file, path, ignoreCase: true);
        Assert.True(File.Exists(bin));
        Assert.Contains("$Recycle.Bin", bin, StringComparison.OrdinalIgnoreCase);
        // only this test's own file leaves the bin: the $R file and its $I record
        File.Delete(bin!);
        File.Delete(Path.Combine(Path.GetDirectoryName(bin)!, "$I" + Path.GetFileName(bin)![2..]));
    }
}
