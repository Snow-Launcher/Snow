using System.Text.Json;
using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class JoinCommandLineTests
{
    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    [Fact]
    public void Reads_the_multiplayer_command_line()
    {
        Assert.Equal("-webMode MP", JoinService.CommandLine(Json("""{"type":"success","data":{"commandLine":{"0":"-webMode SP","1":"-webMode MP"}}}""")));
    }

    [Fact]
    public void Missing_settings_give_null_instead_of_throwing()
    {
        Assert.Null(JoinService.CommandLine(Json("""{"type":"error","message":"SESSION_EXPIRED","data":[]}""")));
        Assert.Null(JoinService.CommandLine(Json("""{"type":"success","data":{"commandLine":{"0":"-webMode SP"}}}""")));
        Assert.Null(JoinService.CommandLine(Json("""{"data":null}""")));
    }
}
