using Snow.App;
using Snow.Content.Install;
using Xunit;

namespace Snow.Core.Tests;

public class AppFixTests
{
    private sealed class ListReporter : IReporter
    {
        public List<string> Warnings { get; } = new();
        public void Info(string message) { }
        public void Warn(string message) => Warnings.Add(message);
    }

    [Fact]
    public void Fallback_stays_quiet_for_network_and_data_failures()
    {
        var reporter = new ListReporter();
        Fallback.Report(reporter, "Lookup", new HttpRequestException("offline"));
        Fallback.Report(reporter, "Lookup", new System.Text.Json.JsonException("bad"));
        Fallback.Report(reporter, "Lookup", new TaskCanceledException());
        Assert.Empty(reporter.Warnings);
    }

    [Fact]
    public void Fallback_reports_programming_errors()
    {
        var reporter = new ListReporter();
        Fallback.Report(reporter, "Lookup", new ArgumentOutOfRangeException("boom"));
        Fallback.Report(reporter, "Lookup", new KeyNotFoundException("gone"));
        Assert.Equal(2, reporter.Warnings.Count);
        Assert.Contains("ArgumentOutOfRangeException", reporter.Warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Touchup_stuck_once_is_run_again()
    {
        var runs = 0;
        var code = await GameSetup.RunTouchupStepAsync(() =>
        {
            runs++;
            return runs == 1 ? throw new TouchupStuckException("stuck") : Task.FromResult(0);
        }, new ListReporter());
        Assert.Equal(0, code);
        Assert.Equal(2, runs);
    }

    [Fact]
    public async Task Touchup_stuck_every_time_gives_up_after_the_attempts()
    {
        var runs = 0;
        await Assert.ThrowsAsync<TouchupStuckException>(() => GameSetup.RunTouchupStepAsync(() =>
        {
            runs++;
            throw new TouchupStuckException("stuck");
        }, new ListReporter()));
        Assert.Equal(GameSetup.TouchupAttempts, runs);
    }

    [Fact]
    public async Task Touchup_still_running_is_not_run_again()
    {
        var runs = 0;
        await Assert.ThrowsAsync<TouchupStillRunningException>(() => GameSetup.RunTouchupStepAsync(() =>
        {
            runs++;
            throw new TouchupStillRunningException(42, "still running");
        }, new ListReporter()));
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task Touchup_without_permission_does_not_ask_twice()
    {
        var runs = 0;
        await Assert.ThrowsAsync<TouchupDeclinedException>(() => GameSetup.RunTouchupStepAsync(() =>
        {
            runs++;
            throw new TouchupDeclinedException();
        }, new ListReporter()));
        Assert.Equal(1, runs);
    }
}
