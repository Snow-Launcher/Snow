using Snow.App;

namespace Snow.Core.Tests;

public sealed class SnowLogTests
{
    private static readonly DateTime At = new(2026, 12, 12, 20, 5, 0, DateTimeKind.Local);

    private static void InFolder(Action<string> test)
    {
        var folder = Directory.CreateTempSubdirectory("snow-log-").FullName;
        try { test(folder); }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Messages_stay_after_a_restart_and_each_run_names_its_version() => InFolder(folder =>
    {
        new SnowLog(folder).Write(At, warning: false, "Battlefield 3: ERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER (kicked)");
        var second = new SnowLog(folder);
        second.Write(At.AddMinutes(5), warning: true, "No server to join.");
        second.Write(At.AddMinutes(6), warning: false, "Battlelog launched Battlefield 3.");

        var text = File.ReadAllText(Path.Combine(folder, SnowLog.FileName));
        Assert.Contains("2026-12-12 20:05:00   Battlefield 3: ERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER (kicked)", text);
        Assert.Contains("2026-12-12 20:10:00 ! No server to join.", text);
        Assert.Equal(2, text.Split("--- 2026-12-12").Length - 1);
    });

    [Fact]
    public void A_full_log_becomes_the_older_one() => InFolder(folder =>
    {
        var log = new SnowLog(folder, maxBytes: 10);
        log.Write(At, warning: false, "first");
        log.Write(At, warning: false, "second");
        log.Write(At, warning: false, "third");

        Assert.Contains("third", File.ReadAllText(Path.Combine(folder, SnowLog.FileName)));
        var older = File.ReadAllText(Path.Combine(folder, SnowLog.OlderFileName));
        Assert.Contains("second", older);
        Assert.DoesNotContain("first", older);
    });

    [Theory]
    [InlineData("GET https://x.ea.com/auth?client_id=battlelog&access_token=abc.def&locale=en", "GET https://x.ea.com/auth?client_id=battlelog&access_token=<hidden>&locale=en")]
    [InlineData("https://battlelog.battlefield.com/bf3/sso/?tokentype=code&code=QUOxAP5", "https://battlelog.battlefield.com/bf3/sso/?tokentype=code&code=<hidden>")]
    [InlineData("start -authCode QUOxAP5 -role soldier", "start -authCode <hidden> -role soldier")]
    [InlineData("signed in as someone@example.com.", "signed in as <hidden>.")]
    public void Sign_in_data_never_reaches_the_file(string message, string expected) => Assert.Equal(expected, SnowLog.Clean(message));

    [Fact]
    public void Long_tokens_are_hidden_and_the_users_folder_is_shortened()
    {
        Assert.Equal("token <hidden> end", SnowLog.Clean($"token {new string('A', 212)} end"));
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal(Path.Combine("~", "Games", "bf3.exe"), SnowLog.Clean(Path.Combine(home, "Games", "bf3.exe")));
    }

    [Theory]
    [InlineData("Battlefield 3: ERR_DISCONNECT_GAME_KICKEDVIAPUNKBUSTER (PunkBuster kicked you: GLOBAL PunkBuster GUID BAN 58a4ec43)")]
    [InlineData("Touchup exited with code 5.")]
    [InlineData("Battlelog posted an offer we can't place: OFB-EAST:109552154@subscription. Not launching.")]
    [InlineData("Launching Battlefield 3. [SUPER@ [SiC] S4 TDM Team Death Match - discord.gg/supersic]")]
    public void What_a_bug_report_needs_stays(string message) => Assert.Equal(message, SnowLog.Clean(message));
}
