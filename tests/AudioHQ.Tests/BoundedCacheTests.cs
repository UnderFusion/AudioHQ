using AudioHQ.Core;

namespace AudioHQ.Tests;

/// <summary>
/// The bounded cache backs the static process-metadata and icon caches on the per-app
/// mixer snapshot path. It has to stay at a fixed size, keep duplicates to one entry, and
/// expire stale entries (a recycled pid) without a real clock.
/// </summary>
public sealed class BoundedCacheTests
{
    [Fact]
    public void Set_EvictsLeastRecentlyUsed_WhenCapacityIsExceeded()
    {
        var cache = new BoundedCache<string, int>(2);
        cache.Set("a", 1);
        cache.Set("b", 2);
        Assert.True(cache.TryGet("a", out _)); // "a" becomes most recently used

        cache.Set("c", 3);

        Assert.Equal(2, cache.Count);
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("a", out var a));
        Assert.Equal(1, a);
        Assert.True(cache.TryGet("c", out var c));
        Assert.Equal(3, c);
    }

    [Fact]
    public void Set_SameKeyAgain_ReplacesEntry_AndCountStaysBounded()
    {
        var cache = new BoundedCache<string, int>(4);
        for (int i = 0; i < 20; i++) cache.Set("same", i);

        Assert.Equal(1, cache.Count);
        Assert.True(cache.TryGet("same", out var value));
        Assert.Equal(19, value);
    }

    [Fact]
    public void Set_DistinctKeys_NeverExceedsCapacity()
    {
        var cache = new BoundedCache<int, int>(3);
        for (int i = 0; i < 100; i++) cache.Set(i, i);

        Assert.Equal(3, cache.Count);
        Assert.Equal(3, cache.Capacity);
    }

    [Fact]
    public void TryGet_ExpiresEntryAtTtl_AndDropsIt()
    {
        long now = 0;
        var cache = new BoundedCache<string, int>(
            8, TimeSpan.FromMilliseconds(50), comparer: null, nowMs: () => now);
        cache.Set("k", 7);

        now = 49;
        Assert.True(cache.TryGet("k", out var value));
        Assert.Equal(7, value);

        now = 50;
        Assert.False(cache.TryGet("k", out _));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void Set_RefreshesTimestamp_SoTouchedEntryDoesNotExpire()
    {
        long now = 0;
        var cache = new BoundedCache<string, int>(
            8, TimeSpan.FromMilliseconds(50), comparer: null, nowMs: () => now);
        cache.Set("k", 1);

        now = 40;
        cache.Set("k", 2); // replace + restamp

        now = 80;
        Assert.True(cache.TryGet("k", out var value));
        Assert.Equal(2, value);
    }

    [Fact]
    public void TryGet_CanStoreNullValues()
    {
        // The icon cache remembers "no icon" as a cached null so it is not retried.
        var cache = new BoundedCache<string, string?>(4);
        cache.Set("missing.exe", null);

        Assert.True(cache.TryGet("missing.exe", out var value));
        Assert.Null(value);
    }

    [Fact]
    public void TryGet_UsesInjectedComparer()
    {
        var cache = new BoundedCache<string, int>(4, comparer: StringComparer.OrdinalIgnoreCase);
        cache.Set(@"C:\App\Tool.exe", 1);

        Assert.True(cache.TryGet(@"c:\app\tool.EXE", out var value));
        Assert.Equal(1, value);
    }

    [Fact]
    public void Clear_DropsEveryEntry()
    {
        var cache = new BoundedCache<string, int>(4);
        cache.Set("a", 1);
        cache.Set("b", 2);

        cache.Clear();

        Assert.Equal(0, cache.Count);
        Assert.False(cache.TryGet("a", out _));
    }

    [Fact]
    public void Constructor_RejectsNonPositiveCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundedCache<string, int>(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BoundedCache<string, int>(-1));
    }
}
