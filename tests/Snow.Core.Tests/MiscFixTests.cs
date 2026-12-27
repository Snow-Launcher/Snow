using System.Security.Cryptography;
using System.Text;
using Snow.Activation;
using Snow.LocalServer.Lsx;

namespace Snow.Core.Tests;

public class MiscFixTests
{
    private static readonly string Brand = "Intel(R) Core".PadRight(47, '\0');

    private static HardwareInfo Machine(params HardwareFallback[] fallbacks) => new()
    {
        BoardManufacturer = "ASUS",
        BoardSerial = "BSN1",
        BiosManufacturer = "AMI",
        BiosSerial = "BIOS1",
        OsInstallDate = "20230101120000.000000+060",
        OsSerial = "00330-1",
        VolumeSerial = "1a2b3c4d",
        Hostname = "PC",
        GpuPnpId = @"PCI\VEN_10DE&DEV_2484",
        GpuCandidates = [@"PCI\VEN_10DE&DEV_2484"],
        GpuCandidatesFull = [@"PCI\VEN_10DE&DEV_2484\4&1"],
        CpuManufacturer = "GenuineIntel",
        CpuBrand = Brand,
        CpuEax = 0x906ea,
        CpuEcx = 0x7ffafbbf,
        CpuEdx = 0xbfebfbff,
        Fallbacks = fallbacks,
    };

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350", Justification = "Reproduces EA's SHA-1 machine hash.")]
    private static string Sha1(string text, bool zeroPad)
    {
        var digest = SHA1.HashData(Encoding.UTF8.GetBytes(text));
        return string.Concat(digest.Select(b => b.ToString(zeroPad ? "x2" : "x", CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Hash_V0_HashesHostnameAndRawDate_WithUnpaddedHex()
    {
        const string expected = "ASUS;BSN1;PC;AMI;BIOS1;20230101120000.000000+060;00330-1;";
        var hardware = Machine();
        Assert.Equal(expected, hardware.BuildHashString(0));
        Assert.Equal(Sha1(expected, zeroPad: false), hardware.Hash(0));
    }

    [Fact]
    public void Hash_V2_HashesRawDateAndCutsTheCpuBrandAtItsFirstNul()
    {
        const string expected = @"ASUS;BSN1;AMI;BIOS1;20230101120000.000000+060;00330-1;1a2b3c4d;PCI\VEN_10DE&DEV_2484;GenuineIntel;bfebfbff;7ffafbbf;Intel(R) Core;";
        var hardware = Machine();
        Assert.Equal(expected, hardware.BuildHashString(2));
        Assert.Equal(Sha1(expected, zeroPad: false), hardware.Hash(2));
    }

    [Fact]
    public void Hash_V3_CutsTheCpuBrandAtItsFirstNul()
    {
        const string expected = @"ASUS;BSN1;AMI;BIOS1;1a2b3c4d;PCI\VEN_10DE&DEV_2484;GenuineIntel;bfebfbff;7ffafbbf;Intel(R) Core;";
        var hardware = Machine();
        Assert.Equal(expected, hardware.BuildHashString(3));
        Assert.Equal(Sha1(expected, zeroPad: false), hardware.Hash(3));
    }

    [Fact]
    public void Hash_V4_CutsTheCpuBrandAtItsFirstNul_WithZeroPaddedHex()
    {
        var expected = @"ASUS;BSN1;AMI;BIOS1;1a2b3c4d;PCI\VEN_10DE&DEV_2484;GenuineIntel;BFEBFBFF000906EA;Intel(R) Core;";
        var hardware = Machine();
        Assert.Equal(expected, hardware.BuildHashString(4));
        Assert.Equal(Sha1(expected, zeroPad: true), hardware.Hash(4));
    }

    [Fact]
    public void Hash_V4_TakesTheFirstListedGpu_AndV3TheRealOne()
    {
        const string software = @"PCI\VEN_0005&DEV_0000&SUBSYS_00000000&REV_00";
        const string real = @"PCI\VEN_8086&DEV_A7A0&SUBSYS_00000000&REV_00";
        string[] listed = [software, real];
        var hardware = new HardwareInfo { GpuCandidates = listed, GpuPnpId = HardwareInfo.PreferRealGpu(listed) };

        Assert.Equal(real, hardware.GpuPnpId);
        Assert.Contains($";{real};", hardware.BuildHashString(3), StringComparison.Ordinal);
        Assert.Contains($";{software};", hardware.BuildHashString(4), StringComparison.Ordinal);
        Assert.Null(HardwareInfo.PreferRealGpu([]));
    }

    [Theory]
    [InlineData(4u, "<Nonce>1a2b3c4d</Nonce>", "old", true)]
    [InlineData(4u, "<Nonce>1a2b3c4d</Nonce>", "right", false)]
    [InlineData(4u, "", "old", false)]
    [InlineData(4u, "<Nonce>1a2b3c4d</Nonce><GameToken>token</GameToken>", "old", false)]
    [InlineData(3u, "<Nonce>1a2b3c4d</Nonce>", "old", false)]
    public void Only_a_v4_license_Snow_requested_for_another_hash_is_wrong(uint version, string extra, string hash, bool wrong)
    {
        var license = LicenseStore.Parse($"<License><MachineHash>{hash}</MachineHash>{extra}</License>");
        Assert.Equal(wrong, license.IsWrongSnowLicense(version, () => "right"));
    }

    [Fact]
    public void UnknownHashedFields_OnlyListsFallbacksTheVersionHashes()
    {
        var hardware = Machine(new HardwareFallback(HardwareField.OsInstallDate, "WMI failed"));
        Assert.Single(hardware.UnknownHashedFields(0));
        Assert.Empty(hardware.UnknownHashedFields(3));
    }

    [Fact]
    public void Sweep_ContainsTheDeterministicHash()
    {
        var hardware = Machine();
        var sweep = new MachineHashSweep(hardware);
        Assert.Contains(sweep.HostnameAndDateVariants(0), c => c.Recipe == "host/date.raw/x" && c.Hash == hardware.Hash(0));
        Assert.Contains(sweep.GpuVariants(3), c => c.Hash == hardware.Hash(3));
        Assert.Contains(sweep.All(), c => c.Hash == hardware.Hash(4));
    }

    [Fact]
    public void CimDateTime_KeepsCimAndConvertsIso()
    {
        Assert.True(CimDateTime.TryNormalize("20230101120000.000000+060", out var kept));
        Assert.Equal("20230101120000.000000+060", kept);
        Assert.True(CimDateTime.TryNormalize("2023-01-01T12:00:00.5+01:00", out var converted));
        Assert.Equal("20230101120000.500000+060", converted);
        Assert.True(CimDateTime.TryNormalize("2023-01-01T12:00:00-05:30", out var negative));
        Assert.Equal("20230101120000.000000-330", negative);
        Assert.False(CimDateTime.TryNormalize("not a date", out _));
    }

    [Fact]
    public void LsxFrame_WithEmptyVersionAttribute_Parses()
    {
        var lsx = LsxServer.ParseFrame(
            "<LSX><Request recipient=\"EALS\" id=\"1\"><GetConfig version=\"\" /></Request></LSX>", out var error);
        Assert.Null(error);
        Assert.Equal("", (string?)lsx!.Element("Request")!.Element("GetConfig")!.Attribute("version"));
    }

    [Fact]
    public void LsxFrame_WithEmptyAndRealVersionAttribute_KeepsTheRealOne()
    {
        var lsx = LsxServer.ParseFrame(
            "<LSX><Request recipient=\"EALS\" id=\"1\"><ChallengeResponse response=\"ab\" key=\"cd\" securityKey=\"\" version=\"\" version=\"3\"><ContentId>198470</ContentId><Title/></ChallengeResponse></Request></LSX>",
            out var error);
        Assert.Null(error);
        var hello = lsx!.Element("Request")!.Element("ChallengeResponse")!;
        Assert.Equal("3", (string?)hello.Attribute("version"));
        Assert.Equal("", (string?)hello.Attribute("securityKey"));
        Assert.Equal("198470", (string?)hello.Element("ContentId"));
    }

    [Fact]
    public void LsxFrame_ThatParses_IsNotRewritten()
    {
        var lsx = LsxServer.ParseFrame("<LSX><Request><SetPresence><![CDATA[a version=\"\" version=\"3\"]]></SetPresence></Request></LSX>", out var error);
        Assert.Null(error);
        Assert.Equal("a version=\"\" version=\"3\"", (string?)lsx!.Element("Request")!.Element("SetPresence"));
    }

    [Fact]
    public void LsxFrame_WithTwoDifferentVersions_IsRejected()
    {
        Assert.Null(LsxServer.ParseFrame("<LSX><Response><ChallengeResponse version=\"2\" version=\"3\" /></Response></LSX>", out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void LsxFrame_TrimsByteOrderMarkAndNulTerminator()
    {
        var lsx = LsxServer.ParseFrame("﻿<LSX><Request id=\"2\"><GetSetting SettingId=\"ENVIRONMENT\" /></Request></LSX>\0", out var error);
        Assert.Null(error);
        Assert.Equal("2", (string?)lsx!.Element("Request")!.Attribute("id"));
    }

    [Fact]
    public void LsxFrame_ReportsMalformedOrForeignFrames()
    {
        Assert.Null(LsxServer.ParseFrame("<LSX><Request>", out var malformed));
        Assert.NotNull(malformed);
        Assert.Null(LsxServer.ParseFrame("<Other />", out var foreign));
        Assert.NotNull(foreign);
        Assert.Null(LsxServer.ParseFrame("", out var empty));
        Assert.Null(empty);
    }

}
