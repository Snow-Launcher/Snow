using Snow.App;
using Xunit;

namespace Snow.Core.Tests;

public sealed class CommandLineWindowTests
{
    [Fact]
    public void The_first_installed_terminal_runs_a_shell_that_stays_open()
    {
        var start = CommandLineWindow.Linux(name => name is "alacritty" or "konsole" ? "/usr/bin/" + name : null)!;

        Assert.Equal("/usr/bin/konsole", start.FileName);
        Assert.Equal(["-e", "/bin/sh", "-c"], start.ArgumentList.Take(3));
        Assert.StartsWith("echo \"Type 'snow help' to see every command.\"; ", start.ArgumentList[3], StringComparison.Ordinal);
        Assert.EndsWith("exec \"${SHELL:-/bin/sh}\"", start.ArgumentList[3], StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_terminal_nothing_is_started() => Assert.Null(CommandLineWindow.Linux(_ => null));
}
