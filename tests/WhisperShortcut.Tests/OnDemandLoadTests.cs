using System.Diagnostics;
using WhisperShortcut.Core;
using Xunit;

namespace WhisperShortcut.Tests;

public class OnDemandLoadTests
{
    private sealed class Counter { public int Calls; }

    [Fact]
    public async Task NotAllowed_NeverLoads_AndDoesNotWait_UntilAllowed()
    {
        bool allowed = false;
        var c = new Counter();
        var load = new OnDemandLoad<object>(_ => { c.Calls++; return Task.FromResult(new object()); }, () => allowed);
        load.Start();
        var watch = Stopwatch.StartNew();
        Assert.Null(await load.GetAsync(TimeSpan.FromSeconds(1), default));
        Assert.True(watch.ElapsedMilliseconds < 500);
        Assert.Equal(0, c.Calls);
        Assert.False(load.IsReady);

        allowed = true;
        Assert.NotNull(await load.GetAsync(TimeSpan.FromSeconds(2), default));
        Assert.Equal(1, c.Calls);
    }

    [Fact]
    public async Task LoadsOnce()
    {
        var c = new Counter();
        var load = new OnDemandLoad<string>(_ => { Interlocked.Increment(ref c.Calls); return Task.FromResult("x"); }, () => true);
        Assert.Equal("x", await load.GetAsync(TimeSpan.FromSeconds(2), default));
        Assert.Equal("x", await load.GetAsync(TimeSpan.FromSeconds(2), default));
        Assert.Equal(1, c.Calls);
        Assert.True(load.IsReady);
    }

    [Fact]
    public async Task BoundedWait_ReturnsNull_ThenValueOnceLoaded()
    {
        var tcs = new TaskCompletionSource<string>();
        var load = new OnDemandLoad<string>(_ => tcs.Task, () => true);
        var watch = Stopwatch.StartNew();
        Assert.Null(await load.GetAsync(TimeSpan.FromMilliseconds(300), default));
        Assert.InRange(watch.ElapsedMilliseconds, 250, 3000);

        tcs.SetResult("late");
        var deadline = Stopwatch.StartNew();
        while (!load.IsReady && deadline.ElapsedMilliseconds < 2000) await Task.Delay(10);
        Assert.Equal("late", await load.GetAsync(TimeSpan.Zero, default));
    }

    [Fact]
    public async Task ZeroWait_DoesNotWait_ButStarts()
    {
        var c = new Counter();
        var tcs = new TaskCompletionSource<string>();
        var load = new OnDemandLoad<string>(_ => { Interlocked.Increment(ref c.Calls); return tcs.Task; }, () => true);
        Assert.Null(await load.GetAsync(TimeSpan.Zero, default));
        var deadline = Stopwatch.StartNew();
        while (Volatile.Read(ref c.Calls) == 0 && deadline.ElapsedMilliseconds < 2000) await Task.Delay(10);
        Assert.Equal(1, c.Calls);
    }

    [Fact]
    public async Task FailedLoad_IsNotRetried()
    {
        var c = new Counter();
        var load = new OnDemandLoad<string>(_ => { Interlocked.Increment(ref c.Calls); throw new InvalidOperationException("boom"); }, () => true);
        Assert.Null(await load.GetAsync(TimeSpan.FromSeconds(2), default));
        Assert.False(load.IsReady);
        Assert.Null(await load.GetAsync(TimeSpan.FromSeconds(2), default));
        Assert.Equal(1, c.Calls);
    }

    [Fact]
    public async Task Cancellation_Throws()
    {
        var tcs = new TaskCompletionSource<string>();
        var load = new OnDemandLoad<string>(_ => tcs.Task, () => true);
        using var cts = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load.GetAsync(TimeSpan.FromSeconds(10), cts.Token));
    }
}
