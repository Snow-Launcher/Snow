using System.Xml.Linq;
using Snow.Content.Install;
using Snow.Core.Game;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public sealed class InstallerManifestTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-manifest-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "Manifests", name + ".xml");

    private static XDocument Document(string name) => XDocument.Load(FixturePath(name));

    private static InstallerManifest Fixture(string name) => InstallerManifest.Parse(Document(name));

    [Theory]
    [InlineData("battlefield-2042", true)]
    [InlineData("battlefield-4", false)]
    [InlineData("the-sims-4", false)]
    [InlineData("mirrors-edge", false)]
    public void Only_the_games_own_manifest_is_for_it(string fixture, bool own)
    {
        const string key = @"SOFTWARE\EA Games\Battlefield 2042";
        var bf2042 = new GameProfile("bf2042", "Battlefield 2042", @"__Installer\installerdata.xml", key, key, "Install Dir", "193874", "", "");

        Assert.Equal(own, Fixture(fixture).IsFor(bf2042));
        Assert.Equal(own, Fixture(fixture).IsFor(bf2042 with { ContentId = "another edition" }));
        Assert.Equal(own, Fixture(fixture).IsFor(bf2042 with { RegistryKey = "", RegistryKeyFallback = "" }));
    }

    private string GameWith(string fixture, params string[] files)
    {
        Directory.CreateDirectory(Path.Combine(_dir, "__Installer"));
        File.Copy(FixturePath(fixture), Path.Combine(_dir, "__Installer", "installerdata.xml"), overwrite: true);
        foreach (var file in files)
        {
            var full = Path.Combine(new[] { _dir }.Concat(file.Split('/')).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "");
        }
        return _dir;
    }

    [Theory]
    [InlineData("jade-empire", InstallerManifestFormat.Dip, "4.0", "1.0.1.2")]
    [InlineData("dragon-age-origins", InstallerManifestFormat.Legacy, "3.0", "1.05.13263.0")]
    [InlineData("dragon-age-2", InstallerManifestFormat.Legacy, "2.2", "1.04.8524.0")]
    [InlineData("mass-effect-3", InstallerManifestFormat.Legacy, "2.1", "1.05.0.0")]
    [InlineData("crysis-2", InstallerManifestFormat.Legacy, "3.0", "1.9.0.0")]
    [InlineData("crysis-warhead", InstallerManifestFormat.Dip, "4.0", "1.1.1.711")]
    [InlineData("dead-space-2", InstallerManifestFormat.Legacy, "2.1", "1.0.941.0")]
    [InlineData("dead-space-3", InstallerManifestFormat.Legacy, "2.1", "1.0.0.0")]
    [InlineData("medal-of-honor", InstallerManifestFormat.Legacy, "1.0", "1.0.0.0")]
    [InlineData("mirrors-edge", InstallerManifestFormat.Dip, "4.0", "1.0.1.0")]
    [InlineData("battlefield-1", InstallerManifestFormat.Dip, "4.0", "1.0.78.30969")]
    [InlineData("battlefield-3", InstallerManifestFormat.Legacy, "2.1", "1.6.0.0")]
    [InlineData("battlefield-1942", InstallerManifestFormat.Legacy, "2.1", "1.6.20.0")]
    [InlineData("battlefield-4", InstallerManifestFormat.Dip, "4.0", "1.8.2.48475")]
    [InlineData("battlefield-2042", InstallerManifestFormat.Dip, "4.0", "1.0.78.48270")]
    [InlineData("battlefield-hardline", InstallerManifestFormat.Legacy, "3.0", "1.4.0.10")]
    [InlineData("the-sims-4", InstallerManifestFormat.Dip, "4.0", "1.129.39.1030")]
    public void Reads_every_format_and_encoding(string name, InstallerManifestFormat format, string manifestVersion, string gameVersion)
    {
        var manifest = Fixture(name);

        Assert.Equal(format, manifest.Format);
        Assert.Equal(manifestVersion, manifest.ManifestVersion);
        Assert.Equal(gameVersion, manifest.GameVersion);
        Assert.NotNull(manifest.Touchup);
        Assert.NotEmpty(manifest.Locales);
    }

    [Theory]
    [InlineData("battlefield-4", "1.8.2.48475")]
    [InlineData("crysis-warhead", "1.1.1.711")]
    [InlineData("battlefield-hardline", "1.4.0.10")]
    [InlineData("dragon-age-origins", null)]
    [InlineData("crysis-2", null)]
    [InlineData("battlefield-3", null)]
    [InlineData("medal-of-honor", null)]
    [InlineData("battlefield-1942", null)]
    public void Version_is_used_for_updates_only_when_the_manifest_says_so(string name, string? expected)
    {
        Assert.Equal(expected, Fixture(name).VersionForUpdateCheck);
        Assert.Equal(expected, InstalledBuild.InstallerVersion(Document(name)));
    }

    [Fact]
    public void Reads_content_ids_from_the_list_only()
    {
        Assert.Equal(new[] { "71073", "71338", "71183", "1005692" }, Fixture("mass-effect-3").ContentIds);
        Assert.Empty(Fixture("medal-of-honor").ContentIds);
        Assert.Equal(new[] { "1011164", "1015875", "1015876" }, Fixture("the-sims-4").ContentIds);
    }

    [Fact]
    public void Reads_feature_flags_under_both_spellings()
    {
        Assert.True(Fixture("battlefield-4").Flag("forceTouchupInstallerAfterUpdate"));
        Assert.True(Fixture("mass-effect-3").Flag("forceTouchupInstallerAfterUpdate"));
        Assert.False(Fixture("dead-space-2").Flag("forceTouchupInstallerAfterUpdate") ?? false);
        Assert.True(Fixture("crysis-warhead").UseGameVersionFromManifest);
        Assert.False(Fixture("dragon-age-2").Flag("treatUpdatesAsMandatory"));
        Assert.True(Fixture("battlefield-4").Flag("languageChangeSupport"));
    }

    [Fact]
    public void Reads_launchers_with_their_attributes()
    {
        var bf1 = Fixture("battlefield-1").Launchers;
        Assert.Equal(2, bf1.Count);
        Assert.True(bf1[0].Trial);
        Assert.Equal("-trial", bf1[0].Parameters);
        Assert.Equal("EAAntiCheat.GameServiceLauncher.exe", bf1[1].FilePath);

        var bf4 = Fixture("battlefield-4").Launchers;
        Assert.Equal(new[] { true, false }, bf4.Select(l => l.Requires64BitOs));

        var sims = Fixture("the-sims-4").Launchers.Single();
        Assert.Equal(@"Game\Bin\TS4_Launcher_x64.exe", sims.FilePath);
        Assert.False(sims.Hidden);

        Assert.Equal(@"bin_ship\DragonAge2.exe", Fixture("dragon-age-2").Launchers.Single().FilePath);
        Assert.Empty(Fixture("jade-empire").Launchers);
        Assert.Empty(Fixture("crysis-warhead").Launchers);
        Assert.Empty(Fixture("medal-of-honor").Launchers);
    }

    [Fact]
    public void Launcher_skips_trials_and_keeps_their_parameters_out()
    {
        var dir = GameWith("battlefield-1", "EAAntiCheat.GameServiceLauncher.exe");

        var found = DipManifest.FindLauncher(dir);

        Assert.Equal(Path.Combine(dir, "EAAntiCheat.GameServiceLauncher.exe"), found.ExePath);
        Assert.Equal("", found.Parameters);
    }

    [Theory]
    [InlineData(true, "BFLauncher.exe")]
    [InlineData(false, "BFLauncher_x86.exe")]
    public void Launcher_follows_the_operating_system_bitness(bool is64Bit, string expected)
    {
        var dir = GameWith("battlefield-4", "BFLauncher.exe", "BFLauncher_x86.exe");

        var found = DipManifest.FindLauncher(dir, Fixture("battlefield-4"), "installerdata.xml", is64BitOs: is64Bit);

        Assert.Equal(Path.Combine(dir, expected), found.ExePath);
    }

    [Fact]
    public void Launcher_resolves_nested_paths()
    {
        var dir = GameWith("the-sims-4", "Game/Bin/TS4_Launcher_x64.exe");
        Assert.Equal(Path.Combine(dir, "Game", "Bin", "TS4_Launcher_x64.exe"), DipManifest.FindLauncher(dir).ExePath);
    }

    [Theory]
    [InlineData("crysis-warhead")]
    [InlineData("jade-empire")]
    [InlineData("mass-effect-3")]
    [InlineData("medal-of-honor")]
    [InlineData("battlefield-3")]
    [InlineData("battlefield-1942")]
    public void Launcher_never_falls_back_to_the_installer(string name)
    {
        var dir = GameWith(name, "__Installer/touchup.exe", "__Installer/DISK1/EASetup.exe");

        var found = DipManifest.FindLauncher(dir);

        Assert.Null(found.ExePath);
        Assert.Contains("No launcher", found.Problem);
    }

    [Fact]
    public void Launcher_comes_from_the_catalog_when_the_manifest_has_none()
    {
        var dir = GameWith("mass-effect-3", "__Installer/touchup.exe", "Binaries/Win32/MassEffect3.exe");

        var found = DipManifest.FindLauncher(dir, @"[HKEY_LOCAL_MACHINE\SOFTWARE\BioWare\Mass Effect 3\Install Dir]Binaries\Win32\MassEffect3.exe");

        Assert.Equal(Path.Combine(dir, "Binaries", "Win32", "MassEffect3.exe"), found.ExePath);
    }

    [Fact]
    public void Catalog_launcher_is_refused_when_it_names_an_installer()
    {
        var dir = GameWith("medal-of-honor", "__Installer/DISK1/EASetup.exe");

        var found = DipManifest.FindLauncher(dir, @"[HKEY_LOCAL_MACHINE\SOFTWARE\EA Games\Medal of Honor\Install Dir]__Installer\DISK1\EASetup.exe");

        Assert.Null(found.ExePath);
    }

    [Fact]
    public void Missing_catalog_launcher_is_named_in_the_problem()
    {
        var dir = GameWith("crysis-warhead");

        var found = DipManifest.FindLauncher(dir, @"[HKEY_LOCAL_MACHINE\SOFTWARE\Crytek\Crysis Warhead\Install Dir]\Bin32\Crysis.exe");

        Assert.Null(found.ExePath);
        Assert.Contains("Crysis.exe", found.Problem);
    }

    [Fact]
    public void Medal_of_honor_touchup_is_its_own_setup_with_msi_quoting()
    {
        var dir = GameWith("medal-of-honor", "__Installer/DISK1/EASetup.exe");

        var command = GameTouchup.Resolve(dir, "de_DE", Fixture("medal-of-honor"), @"C:\Program Files\EA Games\Medal of Honor\");

        Assert.NotNull(command);
        Assert.Equal(Path.Combine(dir, "__Installer", "DISK1", "EASetup.exe"), command!.ExecutablePath);
        Assert.Equal(@"-silent ""INSTALLLOCATION=""""C:\Program Files\EA Games\Medal of Honor"""""" -locale de_DE", command.Arguments);
        Assert.Equal(new[] { "-silent", @"INSTALLLOCATION=""C:\Program Files\EA Games\Medal of Honor""", "-locale", "de_DE" }, command.ArgumentList);
    }

    [Theory]
    [InlineData("battlefield-3")]
    [InlineData("battlefield-4")]
    [InlineData("mass-effect-3")]
    [InlineData("crysis-warhead")]
    public void Touchup_arguments_keep_the_install_path_whole(string name)
    {
        var command = GameTouchup.Resolve(_dir, "en_US", Fixture(name), @"C:\Program Files\EA Games\Some Game\");

        Assert.NotNull(command);
        Assert.EndsWith("touchup.exe", command!.ExecutablePath, StringComparison.OrdinalIgnoreCase);
        var argv = command.ArgumentList;
        Assert.Equal(@"C:\Program Files\EA Games\Some Game", argv[argv.ToList().IndexOf("-installPath") + 1]);
        Assert.Equal("en_US", argv[argv.ToList().IndexOf("-locale") + 1]);
    }

    [Fact]
    public void Touchup_has_update_and_repair_variants_falling_back_to_install()
    {
        var bf4 = Fixture("battlefield-4").Touchup!;
        Assert.StartsWith("install -update", bf4.UpdateParameters, StringComparison.Ordinal);
        Assert.StartsWith("install -repair", bf4.RepairParameters, StringComparison.Ordinal);
        var moh = Fixture("medal-of-honor").Touchup!;
        Assert.Equal(moh.Parameters, moh.UpdateParameters);
    }

    [Theory]
    [InlineData("medal-of-honor", "de_DE,en_US,es_ES,fr_FR,it_IT,pl_PL,ru_RU")]
    [InlineData("mirrors-edge", "en_US,en_GB,cs_CZ,de_DE,es_ES,fr_FR,hu_HU,it_IT,ja_JP,ko_KR,pl_PL,pt_BR,ru_RU,zh_TW")]
    [InlineData("mass-effect-3", "ru_RU,fr_FR,it_IT,de_DE,es_ES,pl_PL,en_US")]
    public void Languages_come_from_either_format(string name, string expected) =>
        Assert.Equal(expected.Split(','), GameLanguage.Available(Document(name)));

    [Fact]
    public void Locale_filter_folder_patterns_cover_the_whole_folder()
    {
        var jade = LocaleFilter.Parse(Document("jade-empire"));
        Assert.False(jade.Keep("post/cs_CZ/movies/intro.bik", new[] { "en_US" }));
        Assert.True(jade.Keep("post/cs_CZ/movies/intro.bik", new[] { "cs_CZ" }));

        var dragonAge = LocaleFilter.Parse(Document("dragon-age-2"));
        Assert.False(dragonAge.Keep("modules/campaign_base/audio/vo/de-de/vo_1.fsb", new[] { "en_US" }));
        Assert.True(dragonAge.Keep("modules/campaign_base/audio/vo/de-de/vo_1.fsb", new[] { "de_DE" }));
    }

    [Theory]
    [InlineData("battlefield-2042", "EAAntiCheat.GameServiceLauncher.exe", true)]
    [InlineData("battlefield-2042", "BF2042.exe", false)]
    [InlineData("crysis-2", "system.cfg", true)]
    [InlineData("crysis-warhead", @"Game\Localized\Default.lng", true)]
    [InlineData("dragon-age-origins", "data/DAOriginsConfig.xml", true)]
    [InlineData("battlefield-4", "bf4.exe", false)]
    [InlineData("battlefield-1942", "mods/bf1942/Settings/ServerSettings.con", true)]
    [InlineData("battlefield-1942", "BF1942.exe", false)]
    public void Patching_keeps_files_the_manifest_ignores(string name, string path, bool kept) =>
        Assert.Equal(kept, Fixture(name).IsKeptWhenPatching(path));

    [Fact]
    public void Patching_deletes_are_read()
    {
        Assert.Contains("/data/launcher", Fixture("dragon-age-origins").DeleteWhenPatching);
        Assert.Contains("/Game/Bin/EAWebKit.dll", Fixture("the-sims-4").DeleteWhenPatching);
    }

    [Fact]
    public void Uninstall_entry_comes_from_the_manifest()
    {
        GameWith("battlefield-4");
        Assert.Equal("{ABADE36E-EC37-413B-8179-B432AD3FACE7}", Snow.App.GameUninstall.ManifestUninstallEntry(_dir));
    }

    [Fact]
    public void Old_manifest_without_an_uninstall_entry_has_none()
    {
        GameWith("battlefield-3");
        Assert.Null(Snow.App.GameUninstall.ManifestUninstallEntry(_dir));
    }

    [Theory]
    [InlineData(@"a b c", new[] { "a", "b", "c" })]
    [InlineData(@"""a b"" c", new[] { "a b", "c" })]
    [InlineData(@"""a """"b"""" c""", new[] { @"a ""b"" c" })]
    [InlineData(@"a\\b ""c\\"" d", new[] { @"a\\b", @"c\", "d" })]
    [InlineData(@"a\""b", new[] { @"a""b" })]
    [InlineData("", new string[0])]
    public void Windows_command_line_splits_like_the_c_runtime(string commandLine, string[] expected) =>
        Assert.Equal(expected, WindowsCommandLine.Split(commandLine));
}

public sealed class InstallLocatorManifestTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-locator-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static GameProfile Profile(string check, string executePathOverride = "") => new(
        Id: "me3", DisplayName: "Mass Effect 3", ExecutableName: check,
        RegistryKey: @"SOFTWARE\BioWare\Mass Effect 3", RegistryKeyFallback: @"SOFTWARE\BioWare\Mass Effect 3",
        RegistryValue: "Install Dir", ContentId: "71183", PipeName: "", ProcessName: "MassEffect3")
    {
        ExecutePathOverride = executePathOverride,
    };

    private void Write(string relative)
    {
        var full = Path.Combine(new[] { _dir }.Concat(relative.Split('/')).ToArray());
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, "");
    }

    [Fact]
    public void Validate_takes_the_catalog_executable_when_the_manifest_has_no_launcher()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "__Installer"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Manifests", "mass-effect-3.xml"), Path.Combine(_dir, "__Installer", "installerdata.xml"));
        Write("__Installer/touchup.exe");
        Write("Binaries/Win32/MassEffect3.exe");
        var locator = new InstallLocator(new FakeWine(), new FakeRegistry());

        var withoutOverride = locator.Validate(Profile(@"__Installer\installerdata.xml"), _dir);
        var withOverride = locator.Validate(Profile(@"__Installer\installerdata.xml",
            @"[HKEY_LOCAL_MACHINE\SOFTWARE\BioWare\Mass Effect 3\Install Dir]Binaries\Win32\MassEffect3.exe"), _dir);

        Assert.Null(withoutOverride);
        Assert.Equal(Path.Combine(_dir, "Binaries", "Win32", "MassEffect3.exe"), withOverride?.ExecutablePath);
    }

    [Fact]
    public void Validate_never_launches_an_installer_named_as_the_check_file()
    {
        Write("__Installer/touchup.exe");
        var locator = new InstallLocator(new FakeWine(), new FakeRegistry());

        Assert.Null(locator.Validate(Profile(@"__Installer\touchup.exe"), _dir));
    }
}
