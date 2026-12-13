using Snow.App;
using Snow.Core.Battlelog;

namespace Snow.Core.Tests;

public class KeptSessionsTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 13, 3, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly List<string> _signIns = [];
    private int _checks;
    private bool _valid = true;
    private Task _signInReady = Task.CompletedTask;

    private KeptSessions<object> Create() => new(async account =>
    {
        lock (_signIns) _signIns.Add(account);
        await _signInReady;
        return new object();
    }, (_, _) => { _checks++; return Task.FromResult(_valid); }, _clock);

    [Fact]
    public async Task OneSignInServesEveryone()
    {
        var kept = Create();
        var first = await kept.GetAsync("a", false, default);

        Assert.Same(first, await kept.GetAsync("a", false, default));
        Assert.NotSame(first, await kept.GetAsync("b", false, default));
        Assert.Equal(["a", "b"], _signIns);
        Assert.Equal(0, _checks);
    }

    [Fact]
    public async Task ASignInUnderWayIsSharedAndOutlivesACallerWhoGivesUp()
    {
        var ready = new TaskCompletionSource();
        _signInReady = ready.Task;
        var kept = Create();
        using var giveUp = new CancellationTokenSource();
        var impatient = kept.GetAsync("a", false, giveUp.Token);
        var patient = kept.GetAsync("a", false, default);
        await giveUp.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);
        ready.SetResult();

        Assert.Same(await patient, await kept.GetAsync("a", false, default));
        Assert.Single(_signIns);
    }

    [Fact]
    public async Task AfterAWhileItIsCheckedAndKeptWhenStillSignedIn()
    {
        var kept = Create();
        var first = await kept.GetAsync("a", false, default);
        _clock.Now += KeptSessions<object>.TrustFor;

        Assert.Same(first, await kept.GetAsync("a", false, default));
        Assert.Same(first, await kept.GetAsync("a", false, default));
        Assert.Equal(1, _checks);
        Assert.Single(_signIns);
    }

    [Fact]
    public async Task ASignedOutSessionIsReplaced()
    {
        var kept = Create();
        var first = await kept.GetAsync("a", false, default);
        _valid = false;

        Assert.NotSame(first, await kept.GetAsync("a", true, default));
        Assert.Equal(2, _signIns.Count);
    }

    [Fact]
    public async Task AForgottenOrOldSessionIsNotUsedAgain()
    {
        var kept = Create();
        var first = await kept.GetAsync("a", false, default);
        kept.Forget(first);
        var second = await kept.GetAsync("a", false, default);
        _clock.Now += KeptSessions<object>.Life;
        var third = await kept.GetAsync("a", false, default);

        Assert.NotSame(first, second);
        Assert.NotSame(second, third);
        Assert.Equal(0, _checks);
    }

    [Fact]
    public async Task AFailedSignInIsTriedAgain()
    {
        _signInReady = Task.FromException(new HttpRequestException("down"));
        var kept = Create();
        await Assert.ThrowsAsync<HttpRequestException>(() => kept.GetAsync("a", false, default));
        _signInReady = Task.CompletedTask;

        Assert.NotNull(await kept.GetAsync("a", false, default));
        Assert.Equal(2, _signIns.Count);
    }

    [Theory]
    [InlineData("""{"type":"success","data":{"sessionUserId":"2832661910331831966","feedEvents":[]}}""", "2832661910331831966")]
    [InlineData("""{"type":"success","data":{"sessionUserId":0,"feedEvents":[]}}""", null)]
    [InlineData("<!DOCTYPE html><title>Battlelog</title>", null)]
    public void TheFeedSaysWhoIsSignedIn(string feed, string? user) => Assert.Equal(user, BattlelogSession.SignedInUser(feed));
}
