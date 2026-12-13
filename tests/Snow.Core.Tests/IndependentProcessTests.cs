using System.Collections;
using Snow.Core.Platform;
using Xunit;

namespace Snow.Core.Tests;

public sealed class IndependentProcessTests
{
    [Fact]
    public void The_app_does_not_inherit_the_game_Steam_started() =>
        Assert.Equal("a=1\0Path=C:\\x\0\0", IndependentProcess.EnvironmentBlock(new Hashtable
        {
            ["Path"] = "C:\\x", ["SteamAppId"] = "1238860", ["SteamGameId"] = "1238860", ["STEAMID"] = "1", ["ENABLE_VK_LAYER_VALVE_steam_overlay_1"] = "1", ["a"] = "1",
        }));
}
