using Snow.Content.Library;

namespace Snow.Core.Tests;

public class EaDownloadLimitTests
{
    [Theory]
    [InlineData("SAL query failed: HTTP 200: CG_LIMIT_EXCEEDED", true)]
    [InlineData("SAL query failed: HTTP 200: cg_limit_exceeded for offer", true)]
    [InlineData("SAL query failed: HTTP 500: Internal error", false)]
    public void Ea_download_limit_is_recognised(string message, bool expected) =>
        Assert.Equal(expected, DownloadLimitException.Matches(message));
}
