using Snow.Core.Game;

namespace Snow.Core.Tests;

public class LauncherJoinArgsTests
{
    private const string FromBf4Launcher =
        "-gameId \"11635471460433\" -gameMode \"MP\" -role \"soldier\" -asSpectator \"false\" -parentSessinId -joinWithParty \"false\"";

    [Fact]
    public void The_launchers_join_passes_through_unchanged()
    {
        var (args, problem) = LauncherJoinArgs.Clean(FromBf4Launcher);
        Assert.Null(problem);
        Assert.Equal(FromBf4Launcher, args);
    }

    [Theory]
    [InlineData("-gameId \"1\" -gameMode \"MP\" -dataPath \"C:\\x\"")]
    [InlineData("-gameId \"1\" -role \"soldier\" & calc")]
    [InlineData("-gameId \"1\" -role \"sol\"dier\"")]
    [InlineData("-gameMode \"MP\" -role \"soldier\"")]
    [InlineData("-gameId \"abc\"")]
    [InlineData("")]
    public void Anything_else_is_refused(string commandLine)
    {
        var (args, problem) = LauncherJoinArgs.Clean(commandLine);
        Assert.Null(args);
        Assert.NotNull(problem);
    }

    [Fact]
    public void Snows_own_join_reads_back_as_a_launcher_join()
    {
        Assert.Equal(LauncherJoinArgs.For("42", spectate: false), LauncherJoinArgs.Clean(LauncherJoinArgs.For("42", spectate: false)).Args);
        Assert.Contains("-role \"spectator\" -asSpectator \"true\"", LauncherJoinArgs.For("42", spectate: true), StringComparison.Ordinal);
        Assert.EndsWith(" -serverPassword \"s3cr#t!\"", LauncherJoinArgs.For("42", spectate: false, "s3cr#t!"), StringComparison.Ordinal);
        Assert.Equal(LauncherJoinArgs.For("42", spectate: false), LauncherJoinArgs.For("42", spectate: false, ""));
    }

    [Theory]
    [InlineData("abc123", true)]
    [InlineData("a.b_c!#$%", true)]
    [InlineData("two words", false)]
    [InlineData("pass-word", false)]
    [InlineData("say\"hi", false)]
    [InlineData("", false)]
    public void Only_passwords_that_survive_the_command_line_are_passed(string password, bool passable)
    {
        Assert.Equal(passable, LauncherJoinArgs.IsPassablePassword(password));
    }
}
