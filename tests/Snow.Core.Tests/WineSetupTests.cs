using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public sealed class WineSetupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-wine-setup-" + Guid.NewGuid().ToString("N"));

    private string File => Path.Combine(_dir, "wine.json");

    private WineSetup Setup(Dictionary<string, string>? environment = null) =>
        new(File, name => environment?.GetValueOrDefault(name));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void NothingSavedMeansTheUmuRunnerAndItsDefaultPrefix()
    {
        var effective = Setup().Effective();
        Assert.Equal(WineRunner.Umu, effective.Runner);
        Assert.Equal(WineConfig.DefaultPrefix(WineRunner.Umu), effective.Prefix);
    }

    [Fact]
    public void AGeneralChangeIsSavedAndReadBack()
    {
        Assert.True(Setup().ChangeGeneral(c => c with { Runner = WineRunner.Umu, Prefix = "/games/ea" }));
        var saved = Setup().Saved;
        Assert.Equal(WineRunner.Umu, saved.Runner);
        Assert.Equal("/games/ea", saved.Prefix);
    }

    [Fact]
    public void AChangeThatChangesNothingDoesntWrite()
    {
        var setup = Setup();
        Assert.True(setup.ChangeGeneral(c => c with { Prefix = "/games/ea" }));
        var written = System.IO.File.GetLastWriteTimeUtc(File);
        System.IO.File.SetLastWriteTimeUtc(File, written.AddMinutes(-5));
        Assert.False(setup.ChangeGeneral(c => c with { Prefix = "/games/ea" }));
        Assert.True(setup.ChangeGame("bf4", o => o with { Runner = WineRunner.Umu }));
        System.IO.File.SetLastWriteTimeUtc(File, written.AddMinutes(-5));
        Assert.False(setup.ChangeGame("bf4", o => o with { Runner = WineRunner.Umu }));
        Assert.False(setup.UseGeneral("bf3"));
        Assert.Equal(written.AddMinutes(-5), System.IO.File.GetLastWriteTimeUtc(File));
    }

    [Fact]
    public void NoChangeWithoutAFileCreatesNoFile()
    {
        Assert.False(Setup().ChangeGeneral(c => c));
        Assert.False(System.IO.File.Exists(File));
    }

    [LinuxOnlyFact]
    public void AGameGetsItsOwnSetupAndKeepsTheGeneralOne()
    {
        var setup = Setup();
        setup.ChangeGeneral(c => c with { Prefix = "/games/ea" });
        setup.ChangeGame("battlefield-2042", o => o with { Runner = WineRunner.Umu, Prefix = "/games/umu" });

        Assert.Equal("/games/ea", setup.Effective().Prefix);
        var game = setup.Effective("battlefield-2042");
        Assert.Equal(WineRunner.Umu, game.Runner);
        Assert.Equal("/games/umu", game.Prefix);
        Assert.Equal(WineRunner.Umu, setup.OverrideFor("Battlefield-2042")?.Runner);
    }

    [Fact]
    public void ChangingAGameKeepsWhatItAlreadyHad()
    {
        var setup = Setup();
        setup.ChangeGame("bf4", o => o with { Runner = WineRunner.Proton });
        setup.ChangeGame("BF4", o => o with { Proton = "/opt/proton" });
        var own = setup.OverrideFor("bf4");
        Assert.Equal(WineRunner.Proton, own?.Runner);
        Assert.Equal("/opt/proton", own?.Proton);
        Assert.Single(setup.Saved.Games!);
    }

    [Fact]
    public void AGamesOwnSetupMatchesItsShortNameAndItsSlug()
    {
        var setup = Setup();
        setup.ChangeGame("battlefield-2042", o => o with { Runner = WineRunner.Umu });

        Assert.Equal(WineRunner.Umu, setup.Effective("bf2042").Runner);
        Assert.Equal(WineRunner.Umu, setup.OverrideFor("BF2042")?.Runner);

        setup.ChangeGame("bf2042", o => o with { Proton = "/opt/proton" });
        Assert.Single(setup.Saved.Games!);
        Assert.True(setup.UseGeneral("bf2042"));
        Assert.Null(setup.Saved.Games);
    }

    [Fact]
    public void UsingTheGeneralSetupRemovesTheGamesOwn()
    {
        var setup = Setup();
        setup.ChangeGame("bf4", o => o with { Runner = WineRunner.Proton });
        setup.ChangeGame("bfh", o => o with { Wine = "/opt/wine" });

        Assert.True(setup.UseGeneral("bf4"));
        Assert.Null(setup.OverrideFor("bf4"));
        Assert.NotNull(setup.OverrideFor("bfh"));

        Assert.True(setup.UseGeneral("bfh"));
        Assert.Null(setup.Saved.Games);
        Assert.Equal(WineRunner.Umu, setup.Effective("bf4").Runner);
    }

    [LinuxOnlyFact]
    public void EnvironmentVariablesWinOverWhatsSavedButNotForTheSavedView()
    {
        var setup = Setup(new() { ["SNOW_RUNNER"] = "proton", ["WINEPREFIX"] = "/env/prefix", ["SNOW_WINE"] = "/env/wine" });
        setup.ChangeGeneral(c => c with { Runner = WineRunner.Umu, Prefix = "/games/ea" });

        Assert.Equal(WineRunner.Proton, setup.Effective().Runner);
        Assert.Equal("/env/prefix", setup.Effective().Prefix);
        Assert.Equal(WineRunner.Umu, setup.AsSaved().Runner);
        Assert.Equal("/games/ea", setup.AsSaved().Prefix);

        var overrides = setup.EnvironmentOverrides;
        Assert.Equal("SNOW_RUNNER", overrides.Runner);
        Assert.Equal("WINEPREFIX", overrides.Prefix);
        Assert.Null(overrides.Proton);
        Assert.Equal("SNOW_WINE", overrides.Wine);
    }

    [Fact]
    public void AnUnknownRunnerInTheEnvironmentIsNoOverride()
    {
        var overrides = WineEnvironmentOverrides.From(name => name == "SNOW_RUNNER" ? "lutris" : name == "SNOW_WINEPREFIX" ? "/a" : null);
        Assert.Null(overrides.Runner);
        Assert.Equal("SNOW_WINEPREFIX", overrides.Prefix);
        Assert.True(overrides.Any);
        Assert.False(WineEnvironmentOverrides.From(_ => "").Any);
    }

    [Fact]
    public void AnInstallChoiceSetsTheGamesRunnerPrefixAndProtonButKeepsItsWine()
    {
        var setup = Setup();
        setup.ChangeGame("bf4", o => o with { Wine = "/usr/bin/wine-staging" });

        Assert.True(setup.SetGame("bf4", WineRunner.Umu, "/games/bf4", null));

        Assert.Equal(new WineGameOverride(WineRunner.Umu, "/games/bf4", null, "/usr/bin/wine-staging"), setup.OverrideFor("bf4"));
        Assert.False(setup.SetGame("bf4", WineRunner.Umu, "/games/bf4", null));
    }
}

public sealed class ProtonBuildsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-proton-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private string Build(string place, string name, bool withScript = true)
    {
        var folder = Path.Combine(_dir, place, name);
        Directory.CreateDirectory(folder);
        if (withScript) File.WriteAllText(Path.Combine(folder, "proton"), "#!/usr/bin/env python3");
        return folder;
    }

    [Fact]
    public void OnlyFoldersWithAProtonScriptCount()
    {
        Build("tools", "GE-Proton11-12-x86_64");
        Build("tools", "not-proton", withScript: false);
        Build("common", "Proton 9.0");

        var found = ProtonBuilds.Find([Path.Combine(_dir, "tools"), Path.Combine(_dir, "common"), Path.Combine(_dir, "missing")]);

        Assert.Equal(["Proton 9.0", "GE-Proton11-12-x86_64"], found.Select(b => b.Name).OrderByDescending(n => n, StringComparer.Ordinal));
        Assert.All(found, b => Assert.True(ProtonBuilds.IsProton(b.Path)));
    }

    [Fact]
    public void NewerVersionsComeFirst()
    {
        Build("tools", "GE-Proton11-9-x86_64");
        Build("tools", "GE-Proton11-14-x86_64");
        Build("tools", "GE-Proton11-12-x86_64");

        var found = ProtonBuilds.Find([Path.Combine(_dir, "tools")]);

        Assert.Equal(["GE-Proton11-14-x86_64", "GE-Proton11-12-x86_64", "GE-Proton11-9-x86_64"], found.Select(b => b.Name));
    }

    [LinuxOnlyFact]
    public void APlaceReachedTwiceThroughALinkIsListedOnce()
    {
        Build("Steam/compatibilitytools.d", "GE-Proton11-14-x86_64");
        Directory.CreateDirectory(Path.Combine(_dir, "dot-steam"));
        Directory.CreateSymbolicLink(Path.Combine(_dir, "dot-steam", "root"), Path.Combine(_dir, "Steam"));

        var found = ProtonBuilds.Find([
            Path.Combine(_dir, "dot-steam", "root", "compatibilitytools.d"),
            Path.Combine(_dir, "Steam", "compatibilitytools.d"),
        ]);

        Assert.Single(found);
    }

    [LinuxOnlyFact]
    public void ThePlacesIncludeSteamsAndUmusFolders()
    {
        var places = ProtonBuilds.Places("/home/u");
        Assert.Contains("/home/u/.steam/root/compatibilitytools.d", places);
        Assert.Contains("/home/u/.local/share/Steam/compatibilitytools.d", places);
        Assert.Contains("/home/u/.steam/steam/steamapps/common", places);
    }
}
