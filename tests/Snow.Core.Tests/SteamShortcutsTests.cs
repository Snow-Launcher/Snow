using System.Text;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public class SteamShortcutsTests
{
    private static byte[] SteamFile()
    {
        var b = new List<byte>();
        void Text(string s) { b.AddRange(Encoding.UTF8.GetBytes(s)); b.Add(0); }
        void Str(string key, string value) { b.Add(0x01); Text(key); Text(value); }
        void Int(string key, int value) { b.Add(0x02); Text(key); b.AddRange(BitConverter.GetBytes(value)); }
        b.Add(0x00); Text("shortcuts");
        b.Add(0x00); Text("0");
        Int("appid", unchecked((int)0x8ABCDEF1));
        Str("AppName", "Some Emulator");
        Str("Exe", "\"/usr/bin/emu\"");
        Str("StartDir", "\"/usr/bin/\"");
        Int("LastPlayTime", 1700000000);
        b.Add(0x00); Text("tags"); Str("0", "Favorites"); b.Add(0x08);
        b.Add(0x08);
        b.Add(0x08);
        b.Add(0x08);
        return b.ToArray();
    }

    private static readonly SteamShortcut Bf4 = new("Battlefield 4", "/home/a/.local/bin/snow", "/home/a/.local/bin", "launch bf4 --follow", null);

    [Fact]
    public void SteamsFileRoundTripsByteForByte()
    {
        var file = SteamFile();
        Assert.Equal(file, BinaryVdf.Write(BinaryVdf.Read(file)));
    }

    [Fact]
    public void TheAppIdIsCrc32OfExeAndNameWithTheTopBitSet() =>
        Assert.Equal(0xCBF43926u, SteamShortcuts.AppId("12345", "6789"));

    [Fact]
    public void AddingTwiceKeepsOneEntryAndOthersStay()
    {
        var root = BinaryVdf.Read(SteamFile());
        SteamShortcuts.Upsert(root, Bf4);
        SteamShortcuts.Upsert(root, Bf4 with { LaunchOptions = "launch bf4 --follow --profile x" });
        var list = (VdfMap)root.Get("shortcuts")!;
        Assert.Equal(2, list.Count);
        Assert.Equal(["0", "1"], list.Select(p => p.Key));
        Assert.Equal("Some Emulator", ((VdfMap)list[0].Value).Get("AppName"));
        var ours = (VdfMap)list[1].Value;
        Assert.Equal("\"/home/a/.local/bin/snow\"", ours.Get("Exe"));
        Assert.Equal("launch bf4 --follow --profile x", ours.Get("LaunchOptions"));
        Assert.Equal(unchecked((int)Bf4.AppId), ours.Get("appid"));
        Assert.True(SteamShortcuts.Contains(BinaryVdf.Read(BinaryVdf.Write(root)), Bf4.AppId));
    }

    [Fact]
    public void RemovingRenumbersTheRest()
    {
        var root = SteamShortcuts.Empty();
        SteamShortcuts.Upsert(root, Bf4);
        SteamShortcuts.Upsert(root, Bf4 with { Name = "Battlefield 3", LaunchOptions = "launch bf3 --follow" });
        Assert.True(SteamShortcuts.Remove(root, Bf4.AppId));
        var list = (VdfMap)root.Get("shortcuts")!;
        Assert.Equal(["0"], list.Select(p => p.Key));
        Assert.Equal("Battlefield 3", ((VdfMap)list[0].Value).Get("AppName"));
        Assert.False(SteamShortcuts.Remove(root, Bf4.AppId));
    }

    [Fact]
    public void AnUnknownValueTypeIsRefusedInsteadOfGuessed() =>
        Assert.Throws<InvalidDataException>(() => BinaryVdf.Read([0x05, (byte)'x', 0, 0x08]));
}
