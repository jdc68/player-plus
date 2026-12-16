using PlayerPlus.Core.Caching;

namespace PlayerPlus.Core.Tests;

public sealed class SizedCacheTests
{
    [Fact]
    public void Least_recent_goes_first()
    {
        var cache = new SizedCache<int>(30);
        cache.Add("a", 1, 10);
        cache.Add("b", 2, 10);
        cache.Add("c", 3, 10);
        Assert.True(cache.TryGet("a", out _));
        cache.Add("d", 4, 10);
        cache.Trim([]);
        Assert.False(cache.Contains("b"));
        Assert.True(cache.Contains("a"));
        Assert.Equal(30, cache.Total);
    }

    [Fact]
    public void Kept_keys_survive_above_the_budget()
    {
        var cache = new SizedCache<int>(15);
        cache.Add("a", 1, 10);
        cache.Add("b", 2, 10);
        cache.Trim(["a", "B"]);
        Assert.Equal(2, cache.Count);
        cache.Trim(["b"]);
        Assert.False(cache.Contains("a"));
        Assert.Equal(10, cache.Total);
    }

    [Fact]
    public void Keys_ignore_case_and_replace()
    {
        var cache = new SizedCache<int>(100);
        cache.Add(@"C:\x.jpg", 1, 10);
        cache.Add(@"c:\X.JPG", 2, 20);
        Assert.Equal(1, cache.Count);
        Assert.Equal(20, cache.Total);
        Assert.True(cache.TryGet(@"C:\x.jpg", out var v));
        Assert.Equal(2, v);
    }

    [Fact]
    public void Size_of_counts_present_keys_once()
    {
        var cache = new SizedCache<int>(100);
        cache.Add("a", 1, 10);
        cache.Add("b", 2, 5);
        Assert.Equal(15, cache.SizeOf(["a", "A", "b", "missing"]));
    }

    [Fact]
    public void Lower_budget_trims_and_clear_empties()
    {
        var cache = new SizedCache<int>(100);
        for (var i = 0; i < 10; i++) cache.Add($"k{i}", i, 10);
        cache.Budget = 40;
        cache.Trim([]);
        Assert.Equal(4, cache.Count);
        Assert.True(cache.Contains("k9"));
        cache.Clear();
        Assert.Equal(0, cache.Total);
    }
}
