using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class PrefixProcessesTests
{
    private static string? Host(string image) =>
        image.StartsWith(@"X:\", StringComparison.OrdinalIgnoreCase) ? "/home/u/" + image[3..].Replace('\\', '/') : null;

    [Theory]
    [InlineData(@"X:\Games\Snow\BFH\bfh.exe", true)]
    [InlineData(@"Z:\home\u\Games\Snow\Battlefield 4\bf4.exe", true)]
    [InlineData(@"C:\windows\system32\services.exe", false)]
    [InlineData(@"c:\windows\system32\umu.exe", false)]
    [InlineData(@"X:\.local\share\Snow\bin\snow-state-pipe-relay.exe", false)]
    [InlineData("start.exe", false)]
    [InlineData(@"X:\.local\share\Steam\compatibilitytools.d\GE-Proton11-16-x86_64\files\share\xalia\xalia.exe", false)]
    [InlineData(@"Z:\home\u\.steam\steam\steamapps\common\Proton 9.0\files\share\xalia\xalia.exe", false)]
    [InlineData("/home/u/.local/share/Steam/compatibilitytools.d/GE-Proton/files/bin/wineserver", false)]
    [InlineData("python3", false)]
    public void Programs_are_windows_exes_outside_windows_and_snow(string image, bool program) =>
        Assert.Equal(program, PrefixProcesses.IsProgram(image));

    [Fact]
    public void Background_processes_without_a_program_are_leftovers()
    {
        var use = PrefixProcesses.Classify(
            [(1, "/proton/bin/wineserver"), (2, @"C:\windows\system32\services.exe"), (3, @"X:\.local\share\Snow\bin\snow-discord-bridge.exe"), (4, null)],
            "/home/u/Games/Snow/BFH", Host);

        Assert.Empty(use.Programs);
        Assert.Equal([1, 2, 3], use.Leftovers);
        Assert.False(use.GameItself);
        Assert.False(use.IsFree);
    }

    [Fact]
    public void A_running_game_owns_the_background_processes()
    {
        var use = PrefixProcesses.Classify(
            [(1, "/proton/bin/wineserver"), (2, @"X:\Games\Snow\Battlefield 4\bf4.exe"), (3, @"X:\.local\share\Snow\bin\snow-state-pipe-relay.exe")],
            "/home/u/Games/Snow/BFH", Host);

        Assert.Equal(["bf4.exe"], use.Programs);
        Assert.Empty(use.Leftovers);
        Assert.False(use.GameItself);
    }

    [LinuxOnlyFact]
    public void The_game_itself_running_is_a_switch_not_a_blocker()
    {
        var use = PrefixProcesses.Classify([(2, @"X:\Games\Snow\BFH\bfh.exe")], "/home/u/Games/Snow/BFH", Host);

        Assert.True(use.GameItself);
    }

    [Fact]
    public void An_empty_prefix_is_free() =>
        Assert.True(PrefixProcesses.Classify([], null, Host).IsFree);
}
