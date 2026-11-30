using GrampsWeb.Mcp.Client;
using Xunit;

namespace GrampsWeb.Mcp.Tests.UnitTests;

public class HandleCacheTests
{
    [Fact]
    public async Task DistinctMissingIdsLeaveNoCacheEntriesOrPendingLookups()
    {
        var cache = new HandleCache(1024, TimeProvider.System);
        for (var i = 0; i < 4096; i++)
            Assert.Null(await cache.GetOrResolveAsync($"I{i}", () => Task.FromResult<string?>(null)));

        Assert.Equal((0, 0), cache.Counts);
    }

    [Fact]
    public async Task AtCapacityTheOldestSuccessIsEvicted()
    {
        var cache = new HandleCache(2, TimeProvider.System);
        Task<string?> Read(string key, string handle) =>
            cache.GetOrResolveAsync(key, () => Task.FromResult<string?>(handle));

        await Read("I1", "first");
        await Read("I2", "second");
        Assert.Equal("first", await Read("I1", "unexpected"));
        await Read("I3", "third");

        Assert.Equal((2, 0), cache.Counts);
        Assert.Equal("second", await Read("I2", "unexpected"));
        Assert.Equal("third", await Read("I3", "unexpected"));
        Assert.Equal("reloaded", await Read("I1", "reloaded"));
    }

    [Fact]
    public async Task LookingUpAnotherIdExpiresOldHandlesTenMinutesAfterInsertion()
    {
        var clock = new ManualTime();
        var cache = new HandleCache(2, clock);
        Task<string?> Read(string key, string handle) =>
            cache.GetOrResolveAsync(key, () => Task.FromResult<string?>(handle));

        await Read("I1", "first");
        clock.Elapsed = TimeSpan.FromMinutes(9);
        await Read("I2", "second");
        Assert.Equal("first", await Read("I1", "unexpected"));
        clock.Elapsed = TimeSpan.FromMinutes(10);

        Assert.Equal("second", await Read("I2", "unexpected"));
        Assert.Equal((1, 0), cache.Counts);
        Assert.Equal("reloaded", await Read("I1", "reloaded"));
    }

    [Fact]
    public async Task PendingLookupAllowsOtherIdsAndReleasesItsKeyOnFailure()
    {
        var cache = new HandleCache(1, TimeProvider.System);
        var response = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = cache.GetOrResolveAsync("I1", () => response.Task);
        var second = cache.GetOrResolveAsync("I1", () => throw new InvalidOperationException("Duplicate lookup"));
        Assert.Equal("other", await cache.GetOrResolveAsync("I2", () => Task.FromResult<string?>("other")));
        Assert.Equal((1, 1), cache.Counts);

        response.SetException(new HttpRequestException("Connection interrupted"));
        await Assert.ThrowsAsync<HttpRequestException>(() => first);
        await Assert.ThrowsAsync<HttpRequestException>(() => second);
        Assert.Equal((1, 0), cache.Counts);
        Assert.Equal("found", await cache.GetOrResolveAsync("I1", () => Task.FromResult<string?>("found")));
    }

    private sealed class ManualTime : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Elapsed.Ticks;
    }
}
