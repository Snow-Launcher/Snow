using System.Net;
using System.Text;
using Snow.App;
using Snow.Content.Download;
using Snow.Core.Game;

namespace Snow.Core.Tests;

public class DownloadQueueTests
{
    private static DownloadJob Job(JobKind kind, JobState state, string id = "a1") =>
        new() { Id = id, Kind = kind, State = state, Game = "bf4" };

    [Fact]
    public void A_resumed_job_that_was_refused_blocks_again_when_it_fails_mid_update()
    {
        var refused = Job(JobKind.Update, JobState.Failed) with { LeftFilesAlone = true };
        Assert.False(DownloadJobs.Blocks(refused));

        var resumed = DownloadJobs.Requeued(refused);

        Assert.Equal(JobState.Queued, resumed.State);
        Assert.False(resumed.LeftFilesAlone);
        Assert.True(DownloadJobs.Blocks(resumed with { State = JobState.Failed }));
    }

    [Theory]
    [InlineData(JobState.Queued, true)]
    [InlineData(JobState.Paused, false)]
    [InlineData(JobState.Running, false)]
    [InlineData(JobState.Failed, false)]
    public void Only_a_job_still_queued_is_started(JobState state, bool starts) =>
        Assert.Equal(starts, DownloadJobs.StillQueued([Job(JobKind.Install, state)], "a1"));

    [Theory]
    [InlineData("STAR WARS Battlefront II", "a1")]
    [InlineData("star wars™ battlefront™ ii", "a1")]
    [InlineData("star-wars-battlefront-2", "a1")]
    [InlineData("a1", "a1")]
    [InlineData("STAR WARS Battlefront", "b2")]
    [InlineData("Battlefront", null)]
    [InlineData("™", null)]
    public void A_job_is_found_by_its_name_without_the_trademark_signs(string typed, string? id)
    {
        var two = Job(JobKind.Install, JobState.Failed) with { Game = "star-wars-battlefront-2", Label = "STAR WARS™ Battlefront™ II" };
        var one = Job(JobKind.Install, JobState.Failed, "b2") with { Game = "star-wars-battlefront", Label = "Star Wars™ Battlefront™" };

        Assert.Equal(id, DownloadJobs.Find([two, one], typed)?.Id);
    }

    [Fact]
    public void A_job_cancelled_before_it_starts_is_not_started() =>
        Assert.False(DownloadJobs.StillQueued([Job(JobKind.Install, JobState.Queued, "b2")], "a1"));

    [Theory]
    [InlineData(JobState.Done, 0)]
    [InlineData(JobState.Paused, 3)]
    [InlineData(JobState.Failed, 1)]
    [InlineData(null, 1)]
    public void Following_a_job_exits_with_how_it_ended(JobState? ended, int exit) =>
        Assert.Equal(exit, HostDownloads.FollowExit(ended));

    [Fact]
    public void A_failed_update_blocks_while_its_dlcs_are_marked_mid_update()
    {
        var dir = Path.Combine(Path.GetTempPath(), "snow-dlc-" + Guid.NewGuid().ToString("N"));
        var failed = Job(JobKind.Update, JobState.Failed) with { Dir = dir };
        try
        {
            InstalledBuild.Record(dir, "build-2", "1.2");
            InstalledBuild.Begin(dir, Work.Update);

            Assert.NotNull(DownloadJobs.BlockingLaunch([failed], "bf4", dir));

            InstalledBuild.Finish(dir);

            Assert.Null(DownloadJobs.BlockingLaunch([failed], "bf4", dir));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task A_file_that_fails_its_crc_check_is_not_left_behind_for_resume()
    {
        var name = "a.txt";
        var data = Encoding.ASCII.GetBytes("hello");
        var zip = new byte[30 + name.Length + data.Length];
        BitConverter.GetBytes(0x04034b50u).CopyTo(zip, 0);
        BitConverter.GetBytes((ushort)name.Length).CopyTo(zip, 26);
        Encoding.ASCII.GetBytes(name).CopyTo(zip, 30);
        data.CopyTo(zip, 30 + name.Length);
        var dir = Path.Combine(Path.GetTempPath(), "snow-crc-" + Guid.NewGuid().ToString("N"));
        var dest = Path.Combine(dir, name);
        var handler = new RangeHandler(zip);
        try
        {
            var downloader = new ZipDownloader("http://cdn.invalid/game.zip", new HttpClient(handler));
            var entry = new ZipEntry(name, 0x12345678, ZipEntry.MethodStored, data.Length, data.Length, 0);

            await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadEntryAsync(entry, dest, null, CancellationToken.None));

            Assert.True(handler.DataServed);
            Assert.False(File.Exists(dest));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private sealed class RangeHandler(byte[] zip) : HttpMessageHandler
    {
        public bool DataServed { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var range = request.Headers.Range!.Ranges.Single();
            var from = (int)range.From!.Value;
            var to = (int)range.To!.Value;
            if (from > 0) DataServed = true;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(zip[from..(to + 1)]),
            });
        }
    }
}
