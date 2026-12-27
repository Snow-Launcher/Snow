using Snow.Activation;

namespace Snow.Core.Tests;

public class LicenseClientTests
{
    [Fact]
    public void Pe_product_version_is_read_from_the_fixed_file_info()
    {
        var bytes = new List<byte> { 0x4D, 0x5A, 0x00, 0x00 };
        foreach (var dword in new uint[] { 0xFEEF04BD, 0x00010000, 0x0004000B, 0x0002000B, 0x0004000B, 0x0002000B })
            bytes.AddRange(BitConverter.GetBytes(dword));
        var path = Path.Combine(Path.GetTempPath(), "snow-pe-" + Guid.NewGuid().ToString("N") + ".dll");
        try
        {
            File.WriteAllBytes(path, bytes.ToArray());
            Assert.Equal((4, 11, 2), LicenseClient.ReadPeProductVersion(path));

            File.WriteAllBytes(path, new byte[] { 0x4D, 0x5A, 0x00, 0x00 });
            Assert.Null(LicenseClient.ReadPeProductVersion(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_refusal_names_the_servers_reason_without_the_tokens()
    {
        const string token = "short+token/1";
        var longToken = new string('a', 60);
        var body = System.Text.Encoding.UTF8.GetBytes(
            $"<error>\n  <code>LIMIT</code> {token} {Uri.EscapeDataString(token)} ticket1 {longToken}</error>");

        Assert.Equal("License server returned HTTP 403: <error> <code>LIMIT</code> [redacted] [redacted] [redacted] [redacted]</error>",
            LicenseClient.DescribeRefusal(403, body, token, "ticket1"));
    }

    [Fact]
    public void A_refusal_without_readable_text_names_only_the_status()
    {
        Assert.Equal("License server returned HTTP 409.", LicenseClient.DescribeRefusal(409, []));
        Assert.Equal("License server returned HTTP 409.", LicenseClient.DescribeRefusal(409, [0xFF, 0x00, 0x80]));
        Assert.EndsWith("...", LicenseClient.DescribeRefusal(500, System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("no ", 200)))), StringComparison.Ordinal);
    }
}
