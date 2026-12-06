using Snow.Cli;
using Snow.Core.Platform;

namespace Snow.Core.Tests;

public sealed class WineShowTests
{
    [Fact]
    public void Plain_wine_shows_no_proton_line_even_with_a_proton_left_over() =>
        Assert.Equal(["wine    = /opt/wine/bin/wine"], WineCommands.RunnerLines(WineRunner.Wine, "GE-Proton10-1", "/opt/wine/bin/wine"));

    [Fact]
    public void Umu_shows_its_proton_and_no_wine_line()
    {
        var lines = WineCommands.RunnerLines(WineRunner.Umu, null, "/opt/wine/bin/wine").ToList();

        Assert.Single(lines);
        Assert.StartsWith("proton  = ", lines[0]);
    }

    [Fact]
    public void Proton_without_a_version_says_so() =>
        Assert.Equal(["proton  = (not set)"], WineCommands.RunnerLines(WineRunner.Proton, null, null));
}
