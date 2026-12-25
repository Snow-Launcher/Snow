using System.Diagnostics;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.Core.Tests;

public class VuRoleTests
{
    [Theory]
    [InlineData(null, VuRole.Client)]
    [InlineData("", VuRole.Client)]
    [InlineData(@"""C:\VU\vu.exe"" -gamepath ""D:\BF3\\""", VuRole.Client)]
    [InlineData("vu.exe vu://join/0f-server", VuRole.Client)]
    [InlineData(@"vu.exe -serverInstancePath D:\Instance", VuRole.Client)]
    [InlineData("-server -dedicated", VuRole.Server)]
    [InlineData(@"""C:\VU\vu.exe"" -gamepath ""D:\BF3\\"" -Server -dedicated", VuRole.Server)]
    [InlineData("vu.exe -crashserver pipe", VuRole.CrashHandler)]
    [InlineData("vu.exe -server -crashserver pipe", VuRole.CrashHandler)]
    public void The_command_line_tells_client_server_and_crash_handler_apart(string? commandLine, VuRole role) =>
        Assert.Equal(role, VeniceUnleashed.RoleOf(commandLine));

    [Fact]
    public void A_process_command_line_can_be_read()
    {
        using var self = Process.GetCurrentProcess();

        var commandLine = GameProcesses.CommandLine(self);

        Assert.Contains(Path.GetFileNameWithoutExtension(Environment.GetCommandLineArgs()[0]), commandLine, StringComparison.OrdinalIgnoreCase);
    }
}
