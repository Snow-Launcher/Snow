using System.Text.Json;
using Snow.LocalServer.Battlelog;

namespace Snow.Core.Tests;

public sealed class BattlelogServerTests
{
    [Fact]
    public async Task Ping_replies_stay_valid_json_for_odd_addresses()
    {
        var json = await BattlelogServer.PingServersAsync("bad\"ip,also\\bad");

        using var reply = JsonDocument.Parse(json);
        var entries = reply.RootElement.EnumerateArray().ToList();
        Assert.Equal(["bad\"ip", "also\\bad"], entries.Select(e => e.GetProperty("ip").GetString()));
        Assert.All(entries, e => Assert.Equal(-1, e.GetProperty("time").GetInt64()));
    }
}
