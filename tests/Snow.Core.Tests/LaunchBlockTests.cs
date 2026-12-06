using Snow.App;

namespace Snow.Core.Tests;

public class LaunchBlockTests
{
    private static DownloadJob Job(JobKind kind, JobState state, string game = "sims4", string? dir = null) =>
        new() { Kind = kind, State = state, Game = game, Dir = dir };

    [Theory]
    [InlineData(JobKind.Update, JobState.Queued)]
    [InlineData(JobKind.Update, JobState.Running)]
    [InlineData(JobKind.Update, JobState.Paused)]
    [InlineData(JobKind.Update, JobState.Failed)]
    [InlineData(JobKind.Repair, JobState.Failed)]
    [InlineData(JobKind.Dlc, JobState.Running)]
    [InlineData(JobKind.Language, JobState.Queued)]
    public void A_download_that_changes_the_game_blocks_its_start(JobKind kind, JobState state) =>
        Assert.NotNull(DownloadJobs.BlockingLaunch([Job(kind, state)], "sims4", null));

    [Theory]
    [InlineData(JobKind.Update, JobState.Done)]
    [InlineData(JobKind.Dlc, JobState.Failed)]
    [InlineData(JobKind.Language, JobState.Failed)]
    public void Finished_or_harmless_jobs_do_not_block(JobKind kind, JobState state) =>
        Assert.Null(DownloadJobs.BlockingLaunch([Job(kind, state)], "sims4", null));

    [Fact]
    public void Another_games_download_does_not_block() =>
        Assert.Null(DownloadJobs.BlockingLaunch([Job(JobKind.Update, JobState.Running, "bf4")], "sims4", null));

    [Fact]
    public void A_download_into_the_same_folder_blocks_under_another_name()
    {
        var dir = Path.Combine(Path.GetTempPath(), "The Sims 4");

        Assert.NotNull(DownloadJobs.BlockingLaunch([Job(JobKind.Repair, JobState.Queued, "the-sims-4", dir + Path.DirectorySeparatorChar)], "sims4", dir));
    }

    [Theory]
    [InlineData(JobKind.Install, true)]
    [InlineData(JobKind.Update, true)]
    [InlineData(JobKind.Repair, true)]
    [InlineData(JobKind.Setup, false)]
    [InlineData(JobKind.Dlc, false)]
    [InlineData(JobKind.Language, false)]
    public void Only_failed_jobs_that_left_files_half_replaced_stay_when_the_list_is_cleared(JobKind kind, bool stays) =>
        Assert.Equal(stays, DownloadJobs.Blocks(Job(kind, JobState.Failed)));
}
