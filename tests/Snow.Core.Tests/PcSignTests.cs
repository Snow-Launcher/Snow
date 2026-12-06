using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Snow.Core.Auth;
using Xunit;

namespace Snow.Core.Tests;

public class PcSignTests
{
    private const string SignKeyV1 = "ISa3dpGOc8wW7Adn4auACSQmaccrOyR2";
    private const string SignKeyV2 = "nt5FfJbdPzNcl2pkC3zgjO43Knvscxft";

    [Fact]
    public void Create_has_payload_dot_signature_shape()
    {
        var sign = PcSignProvider.Create();

        var parts = sign.Split('.');
        Assert.Equal(2, parts.Length);
        Assert.NotEmpty(parts[0]);
        Assert.NotEmpty(parts[1]);
        Assert.Matches("^[A-Za-z0-9_-]+$", parts[0]);
        Assert.Matches("^[A-Za-z0-9_-]+$", parts[1]);
    }

    [Fact]
    public void Create_payload_is_json_with_expected_fields()
    {
        var parts = PcSignProvider.Create().Split('.');

        using var doc = JsonDocument.Parse(DecodeBase64Url(parts[0]));
        var root = doc.RootElement;

        foreach (var field in new[] { "av", "bsn", "gid", "hsn", "mid", "msn", "sv", "ts" })
        {
            Assert.True(root.TryGetProperty(field, out _), $"payload missing '{field}'");
        }
        Assert.Equal("v1", root.GetProperty("av").GetString());
        Assert.Contains(root.GetProperty("sv").GetString(), new[] { "v1", "v2" });
    }

    [Fact]
    public void Create_signature_verifies_against_the_sv_key()
    {
        var parts = PcSignProvider.Create().Split('.');
        using var doc = JsonDocument.Parse(DecodeBase64Url(parts[0]));

        var key = doc.RootElement.GetProperty("sv").GetString() == "v1" ? SignKeyV1 : SignKeyV2;
        using var hmac = new HMACSHA256(Encoding.ASCII.GetBytes(key));
        var expected = Pkce.Base64Url(hmac.ComputeHash(Encoding.ASCII.GetBytes(parts[0])));

        Assert.Equal(expected, parts[1]);
    }

    [Fact]
    public void Create_is_non_deterministic_across_calls()
    {
        Assert.NotEqual(PcSignProvider.Create(), PcSignProvider.Create());
    }

    private static byte[] DecodeBase64Url(string value)
    {
        var s = value.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }
}
