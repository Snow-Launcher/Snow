using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class WineTests
{
    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "snow-wine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private const string SystemReg = """
        WINE REGISTRY Version 2
        ;; All keys relative to REGISTRY\\Machine

        #arch=win64

        [Software\\Wow6432Node\\EA Games\\Battlefield 3] 1792425003
        #time=1dd5fe1814ceb6c
        "DisplayName"="Battlefield 3"
        "Install Dir"="C:\\Program Files (x86)\\Origin Games\\Battlefield 3\\"
        "Locale"=str(2):"en_US"
        "Version"=dword:00000001

        [Software\\Wow6432Node\\Origin] 1792425003
        "ClientPath"="C:\\Program Files (x86)\\Origin\\Origin.exe"
        "Quoted"="say \"hi\""
        """;

    [Fact]
    public void Registry_reads_32bit_install_dir_via_wow6432node()
    {
        var dir = NewTempDir();
        try
        {
            var reg = Path.Combine(dir, "system.reg");
            File.WriteAllText(reg, SystemReg);

            Assert.Equal(@"C:\Program Files (x86)\Origin Games\Battlefield 3\",
                WineRegistry.GetMachineString(reg, @"SOFTWARE\EA Games\Battlefield 3", "Install Dir"));
            Assert.Equal(@"C:\Program Files (x86)\Origin\Origin.exe",
                WineRegistry.GetMachineString(reg, @"SOFTWARE\WOW6432Node\Origin", "clientpath"));
            Assert.Equal("en_US", WineRegistry.GetMachineString(reg, @"SOFTWARE\EA Games\Battlefield 3", "Locale"));
            Assert.Equal("say \"hi\"", WineRegistry.GetMachineString(reg, @"SOFTWARE\WOW6432Node\Origin", "Quoted"));
            Assert.Null(WineRegistry.GetMachineString(reg, @"SOFTWARE\EA Games\Battlefield 3", "Version"));
            Assert.Null(WineRegistry.GetMachineString(reg, @"SOFTWARE\EA Games\Battlefield 4", "Install Dir"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Wmic_table_splits_columns_by_header_position()
    {
        var output = "Manufacturer                      SerialNumber                      \r\n" +
                     "FUJITSU CLIENT COMPUTING LIMITED  Serial number                     \r\n" +
                     "\r\n";

        var rows = Wine.ParseWmicTable(output);

        var row = Assert.Single(rows);
        Assert.Equal("FUJITSU CLIENT COMPUTING LIMITED", row["Manufacturer"]);
        Assert.Equal("Serial number", row["serialnumber"]);
    }

    [Fact]
    public void Wmic_table_handles_short_rows_and_no_output()
    {
        Assert.Empty(Wine.ParseWmicTable(""));

        var rows = Wine.ParseWmicTable("Name       Other\r\nN01040018\r\n");
        Assert.Equal("N01040018", rows[0]["Name"]);
        Assert.Equal("", rows[0]["Other"]);
    }

    [Fact]
    public void Wmic_queries_run_in_one_cmd_call_split_by_marker()
    {
        var output = "Manufacturer                      SerialNumber                      \r\n" +
                     "FUJITSU CLIENT COMPUTING LIMITED  DB9D00F98E2C42189E15B749FB492C4A  \r\n" +
                     "@@SNOW@@ \r\n" +
                     "PNPDeviceID                                   \r\n" +
                     "PCI\\VEN_0005&DEV_0000&SUBSYS_00000000&REV_00  \r\n" +
                     "PCI\\VEN_8086&DEV_A7A0&SUBSYS_00000000&REV_00  \r\n" +
                     "@@SNOW@@ \r\n" +
                     "Datentr\u00e4ger in Laufwerk c hat keine Bezeichnung.\r\n" +
                     "Datentr\u00e4gernummer ist 4300-0000\r\n";

        var (tables, volume) = Wine.ParseWmicAll(output, 2);

        Assert.Equal("DB9D00F98E2C42189E15B749FB492C4A", Assert.Single(tables[0])["SerialNumber"]);
        Assert.Equal(2, tables[1].Count);
        Assert.Equal(0x43000000u, volume);

        var (missing, noVolume) = Wine.ParseWmicAll("", 2);
        Assert.All(missing, Assert.Empty);
        Assert.Equal(0u, noVolume);
    }

    [LinuxOnlyFact]
    public void HostPath_matches_windows_relative_path_ignoring_case()
    {
        var dir = NewTempDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "Game", "Bin"));
            var exe = Path.Combine(dir, "Game", "Bin", "TS4_x64.exe");
            File.WriteAllText(exe, "");

            Assert.Equal(exe, HostPath.Combine(dir, @"game\bin\ts4_X64.EXE"));
            Assert.Equal(exe, HostPath.Combine(dir, @"\Game\Bin\TS4_x64.exe"));
            Assert.Equal(Path.Combine(dir, "Game", "missing.exe"), HostPath.Combine(dir, @"Game\missing.exe"));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("wine", WineRunner.Wine)]
    [InlineData("Proton", WineRunner.Proton)]
    [InlineData("umu-run", WineRunner.Umu)]
    public void Runner_names_parse(string text, WineRunner expected)
    {
        Assert.True(WineConfig.TryParseRunner(text, out var runner));
        Assert.Equal(expected, runner);
    }

    [Theory]
    [InlineData(WineRunner.Proton)]
    [InlineData(WineRunner.Umu)]
    public void Proton_and_umu_prefixes_keep_AppData_under_steamuser(WineRunner runner)
    {
        Assert.Equal("steamuser", Wine.PrefixUser(runner));
        using (Wine.Use(new WineConfig { Runner = runner, Prefix = "/games/prefix" }))
            Assert.Equal(Path.Combine("/games/prefix", "drive_c", "users", "steamuser", "AppData", "Local"), Wine.DefaultLocalAppData(runner));
    }

    [Fact]
    public void A_system_wine_prefix_keeps_AppData_under_the_login_name() =>
        Assert.Equal(Environment.UserName, Wine.PrefixUser(WineRunner.Wine));

    [Fact]
    public void A_prefix_without_the_res_protocol_is_recognised()
    {
        var dir = NewTempDir();
        try
        {
            var reg = Path.Combine(dir, "system.reg");
            Assert.False(Wine.HasResProtocol(reg));
            File.WriteAllText(reg, SystemReg);
            Assert.False(Wine.HasResProtocol(reg));
            File.AppendAllText(reg, "\n[Software\\\\Classes\\\\PROTOCOLS\\\\Handler\\\\res] 1796521281\n@=\"res protocol\"\n");
            Assert.True(Wine.HasResProtocol(reg));
        }
        finally { Directory.Delete(dir, true); }
    }
}
