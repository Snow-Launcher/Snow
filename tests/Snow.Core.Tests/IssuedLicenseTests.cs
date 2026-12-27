using System.Text;
using Snow.Activation;

namespace Snow.Core.Tests;

public sealed class IssuedLicenseTests : IDisposable
{
    private const string Content = "1013920";
    private readonly string _root = Directory.CreateTempSubdirectory("snow-licenses").FullName;

    private string Licenses => Directory.CreateDirectory(Path.Combine(_root, "License")).FullName;
    private string Store => Path.Combine(_root, "store");
    private string Primary => Path.Combine(Licenses, Content + ".dlf");
    private string Cached => Path.Combine(Licenses, Content + "_cached.dlf");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static byte[] License(string hash, string extra = "") =>
        [.. new byte[OoaCrypto.SignatureRegion], .. OoaCrypto.Encrypt(Encoding.UTF8.GetBytes($"<License><MachineHash>{hash}</MachineHash>{extra}</License>"))];

    private void Keep() => LicenseStore.KeepIssued(Content, Licenses, Store);
    private bool Restore(string hash) => LicenseStore.RestoreIssued(Content, hash, Licenses, Store);

    [Fact]
    public void Two_hashes_of_one_game_can_be_swapped_back_and_forth()
    {
        File.WriteAllBytes(Primary, License("aa11"));
        Keep();
        File.WriteAllBytes(Primary, License("bb22"));
        Keep();

        Assert.True(Restore("aa11"));
        Assert.Equal(License("aa11"), File.ReadAllBytes(Primary));
        Assert.Equal(License("aa11"), File.ReadAllBytes(Cached));
        Assert.True(Restore("bb22"));
        Assert.Equal(License("bb22"), File.ReadAllBytes(Primary));
        Assert.False(Restore("cc33"));
    }

    [Fact]
    public void The_cached_license_is_stored_too()
    {
        File.WriteAllBytes(Primary, License("aa11"));
        File.WriteAllBytes(Cached, License("bb22"));
        Keep();
        Assert.True(Restore("bb22"));
    }

    [Fact]
    public void A_license_the_game_deleted_is_neither_stored_nor_put_back()
    {
        File.WriteAllBytes(Primary, License("aa11"));
        Keep();
        File.Delete(Primary);
        File.WriteAllBytes(Cached, License("bb22"));
        Keep();

        Assert.False(Restore("aa11"));
        Assert.Single(Directory.GetFiles(Store));
    }

    [Fact]
    public void A_license_without_a_GameToken_does_not_replace_a_stored_one_with_it()
    {
        var withToken = License("aa11", "<GameToken>token</GameToken>");
        File.WriteAllBytes(Primary, withToken);
        Keep();
        File.WriteAllBytes(Primary, License("aa11"));
        Keep();
        Assert.True(Restore("aa11"));
        Assert.Equal(withToken, File.ReadAllBytes(Primary));
    }

    [Theory]
    [InlineData("2020-01-01T00:00:00Z", false)]
    [InlineData("2999-01-01T00:00:00Z", true)]
    [InlineData("", true)]
    [InlineData("nonsense", true)]
    public void An_expired_license_is_not_put_back(string end, bool restored)
    {
        File.WriteAllBytes(Primary, License("aa11", $"<EndTime>{end}</EndTime>"));
        Keep();
        Assert.Equal(restored, Restore("aa11"));
    }

    [Fact]
    public void An_older_license_does_not_replace_a_newer_stored_one()
    {
        var newer = License("aa11", "<GrantTime>2027-02-02T01:40:37Z</GrantTime>");
        File.WriteAllBytes(Primary, newer);
        Keep();
        File.WriteAllBytes(Primary, License("aa11", "<GrantTime>2026-12-27T01:40:37Z</GrantTime>"));
        Keep();
        Assert.True(Restore("aa11"));
        Assert.Equal(newer, File.ReadAllBytes(Primary));
    }

    [Fact]
    public void A_license_ends_exactly_at_its_end_time()
    {
        var license = LicenseStore.Parse("<License><EndTime>2027-02-02T01:40:37Z</EndTime></License>");
        var end = new DateTimeOffset(2027, 2, 2, 1, 40, 37, TimeSpan.Zero);
        Assert.False(license.IsExpired(end.AddSeconds(-1)));
        Assert.True(license.IsExpired(end));
    }

    [Fact]
    public void A_hash_that_is_not_hexadecimal_is_never_used_as_a_file_name()
    {
        File.WriteAllBytes(Primary, License("../../evil"));
        Keep();
        Assert.False(Directory.Exists(Store));
        Assert.False(Restore("../../evil"));
    }

    [Fact]
    public void Blocked_cards_are_listed_by_name()
    {
        File.WriteAllText(Path.Combine(_root, "renderD129"), "");
        File.WriteAllText(Path.Combine(_root, "renderD128"), "");
        File.WriteAllText(Path.Combine(_root, "card1"), "");
        Assert.Equal("renderD128,renderD129", GraphicsAccess.BlockedCards(_root, _ => false));
        Assert.Equal("", GraphicsAccess.BlockedCards(_root, _ => true));
        Assert.Equal("", GraphicsAccess.BlockedCards(Path.Combine(_root, "missing"), _ => false));
    }
}
