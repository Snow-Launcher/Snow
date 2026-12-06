using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class BattlelogPresenceTests
{
    [Fact]
    public void PlayingMpNamesTheServer()
    {
        const string json = """{"type":"success","context":{"profileCommon":{"user":{"presence":{"isOnline":true,"isPlaying":true,"playingMp":{"game":2,"personaId":"783086198","serverGuid":"07c6817d-155b-42fa-aa20-4d62912f0d8b","serverName":"Infinity War","levelName":"MP_001"},"presenceStates":"265","updatedAt":1795879956}}}}}""";
        var server = BattlelogPresence.Parse(json);
        Assert.NotNull(server);
        Assert.Equal("07c6817d-155b-42fa-aa20-4d62912f0d8b", server!.Guid);
        Assert.Equal("Infinity War", server.Name);
        Assert.Equal("783086198", server.PersonaId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1795879956), server.UpdatedAt);
    }

    [Theory]
    [InlineData("""{"context":{"profileCommon":{"user":{"presence":{"isOnline":true,"presenceStates":"1"}}}}}""")]
    [InlineData("""{"context":{"profileCommon":{"user":{"presence":{"isPlaying":false,"playingMp":{"serverGuid":"x"}}}}}}""")]
    [InlineData("<html>not json</html>")]
    [InlineData("")]
    public void NotPlayingIsNull(string json) => Assert.Null(BattlelogPresence.Parse(json));
}
