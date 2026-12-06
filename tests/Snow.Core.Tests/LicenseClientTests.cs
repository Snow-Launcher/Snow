using Snow.Activation;
using Xunit;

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
}
