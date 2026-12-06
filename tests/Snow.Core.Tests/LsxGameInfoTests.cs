using System.Xml.Linq;
using Snow.LocalServer.Lsx;

namespace Snow.Core.Tests;

public class LsxGameInfoTests
{
    [Fact]
    public void All_game_info_carries_the_installed_version_and_languages()
    {
        var game = new LsxGameInfo("Battlefield 4™", "1.8.2.48475", ["en_US", "de_DE"]);

        var answer = XElement.Parse(LsxResponses.AllGameInfo("7", "EbisuSDK", game, "de_DE", new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc)));
        var info = answer.Descendants("GetAllGameInfoResponse").Single();

        Assert.Equal("1.8.2.48475", (string?)info.Attribute("InstalledVersion"));
        Assert.Equal("en_US,de_DE", (string?)info.Attribute("Languages"));
        Assert.Equal("de_DE", (string?)info.Attribute("InstalledLanguage"));
        Assert.Equal("Battlefield 4™", (string?)info.Attribute("DisplayName"));
        Assert.Equal("EbisuSDK", (string?)answer.Element("Response")!.Attribute("sender"));
    }

    [Fact]
    public void Unknown_game_info_falls_back_to_the_language_and_version_zero()
    {
        var info = XElement.Parse(LsxResponses.AllGameInfo("7", "EbisuSDK", null, "en_US", DateTime.UtcNow)).Descendants("GetAllGameInfoResponse").Single();

        Assert.Equal("0", (string?)info.Attribute("InstalledVersion"));
        Assert.Equal("en_US", (string?)info.Attribute("Languages"));
    }

    [Fact]
    public void Chunk_questions_are_answered_as_installed_with_their_chunks()
    {
        var request = XElement.Parse("""<AreChunksInstalled ItemId="Origin.OFR.50.0001456"><ChunkIds>1</ChunkIds><ChunkIds>2</ChunkIds></AreChunksInstalled>""");

        var response = XElement.Parse(LsxResponses.ChunksInstalled("3", "ProgressiveInstallation", request)).Descendants("AreChunksInstalledResponse").Single();

        Assert.Equal("true", (string?)response.Attribute("Installed"));
        Assert.Equal("Origin.OFR.50.0001456", (string?)response.Attribute("ItemId"));
        Assert.Equal(2, response.Elements("ChunkIds").Count());
    }

    [Fact]
    public void Requests_without_data_get_error_success()
    {
        var response = XElement.Parse(LsxResponses.ErrorSuccess("9", "EbisuSDK")).Descendants("ErrorSuccess").Single();

        Assert.Equal("0", (string?)response.Attribute("Code"));
    }
}
