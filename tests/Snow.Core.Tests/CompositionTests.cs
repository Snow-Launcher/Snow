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
        await using var stream = throttle.Throttle(new MemoryStream(data));
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        Assert.Equal(data, copy.ToArray());
    }
}
