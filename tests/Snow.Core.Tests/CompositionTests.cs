using Microsoft.Extensions.DependencyInjection;
using Snow.App;
using Snow.Content.Download;
using Xunit;

namespace Snow.Core.Tests;

public class CompositionTests
{
    private static ServiceProvider Build() =>
        new ServiceCollection().AddSnow().BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

    [Fact]
    public void EveryServiceCanBeBuilt()
    {
        using var services = Build();
        Assert.NotNull(services);
    }

    [Fact]
    public void SharedServicesAreShared()
    {
        using var services = Build();
        Assert.Same(services.GetRequiredService<DownloadThrottle>(), services.GetRequiredService<DownloadThrottle>());
        Assert.Same(services.GetRequiredService<GameResolver>(), services.GetRequiredService<GameResolver>());
    }

    [Fact]
    public void EachLauncherIsItsOwn()
    {
        using var services = Build();
        var a = services.GetRequiredService<LaunchService>();
        var b = services.GetRequiredService<LaunchService>();
        Assert.NotSame(a, b);
        Assert.NotSame(a.Cloud, b.Cloud);
    }
}

public class DownloadThrottleTests
{
    [Fact]
    public async Task WithoutACapReadsNeverWait()
    {
        var throttle = new DownloadThrottle();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 1000; i++) await throttle.TakeAsync(1 << 20, CancellationToken.None);
        Assert.True(watch.ElapsedMilliseconds < 500);
    }

    [Fact]
    public async Task ACapHoldsReadsBack()
    {
        var throttle = new DownloadThrottle { BytesPerSecond = 64 * 1024 };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 8; i++) await throttle.TakeAsync(4096, CancellationToken.None);
        Assert.InRange(watch.ElapsedMilliseconds, 300, 3000);
    }

    [Fact]
    public async Task ThrottlesAreIndependent()
    {
        var capped = new DownloadThrottle { BytesPerSecond = 1024 };
        var free = new DownloadThrottle();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await free.TakeAsync(1 << 20, CancellationToken.None);
        Assert.True(watch.ElapsedMilliseconds < 200);
        Assert.Equal(1024, capped.BytesPerSecond);
    }

    [Fact]
    public async Task AThrottledStreamReadsEverything()
    {
        var data = Enumerable.Range(0, 100_000).Select(i => (byte)i).ToArray();
        var throttle = new DownloadThrottle { BytesPerSecond = 10L << 20 };
        await using var stream = new DownloadBodyStream(new MemoryStream(data), throttle, TimeSpan.FromSeconds(60));
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        Assert.Equal(data, copy.ToArray());
    }

    [Fact]
    public async Task BigReadsGetTheirTurnNextToSmallOnes()
    {
        var throttle = new DownloadThrottle { BytesPerSecond = 1 << 20 };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var small = Enumerable.Range(0, 8).Select(_ => TakeUntilStoppedAsync(throttle, 8 << 10, stop.Token)).ToList();
        var big = TakeUntilStoppedAsync(throttle, 64 << 10, stop.Token);
        await Task.WhenAll(small);
        Assert.True(await big >= 5);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(500_000, 32 << 10)]
    [InlineData(10_000_000, 200_000)]
    [InlineData(1_000_000_000, 4 << 20)]
    public void ConnectionsBufferOnlyAMomentOfTheCap(long cap, int? buffer) =>
        Assert.Equal(buffer, new DownloadThrottle { BytesPerSecond = cap }.ReceiveBuffer);

    [Fact]
    public async Task AnIdleCapSavesUpOnlyAMoment()
    {
        var throttle = new DownloadThrottle { BytesPerSecond = 100_000 };
        await Task.Delay(1000);
        var take = throttle.TakeAsync(60_000, CancellationToken.None).AsTask();
        Assert.False(take.IsCompleted);
        await take;
    }

    [Fact]
    public async Task ANewCapReleasesReadsWaitingOnTheOldOne()
    {
        var throttle = new DownloadThrottle { BytesPerSecond = 1 };
        var waiting = throttle.TakeAsync(4096, CancellationToken.None).AsTask();
        Assert.False(waiting.IsCompleted);
        throttle.BytesPerSecond = 0;
        await waiting.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task WaitingForTheCapIsNotAStalledRead()
    {
        var throttle = new DownloadThrottle { BytesPerSecond = 8192 };
        var received = 0;
        await using var body = new DownloadBodyStream(new MemoryStream(new byte[4096]), throttle, TimeSpan.FromMilliseconds(50), n => received += n);
        await body.ReadExactlyAsync(new byte[4096]);
        Assert.Equal(4096, received);
    }

    [Fact]
    public async Task AReadWithoutDataIsAStalledRead()
    {
        await using var body = new DownloadBodyStream(new SilentStream(), null, TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAsync<TimeoutException>(async () => await body.ReadExactlyAsync(new byte[16]));
    }

    private static async Task<int> TakeUntilStoppedAsync(DownloadThrottle throttle, int bytes, CancellationToken stop)
    {
        var taken = 0;
        try
        {
            while (true)
            {
                await throttle.TakeAsync(bytes, stop);
                taken++;
            }
        }
        catch (OperationCanceledException)
        {
            return taken;
        }
    }

    private sealed class SilentStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }
}
