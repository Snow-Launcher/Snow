using System.Net;
using Snow.App;
using Snow.Content.Servers;
using Snow.Core.Battlelog;

namespace Snow.Core.Tests;

public class JoinTargetTests
{
    private const string Url = "https://battlelog.example/bf3/servers/show/pc/x/x/?json=1&join=true";
    private static readonly JoinTarget FromEa = new("4223558", "Metro", false);

    private sealed class Answers(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public int Asked { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Battlelogs_page_is_used_when_it_has_the_server()
    {
        using var http = new HttpClient(new Answers(HttpStatusCode.OK, """{"data":{"server":{"gameId":"7","name":"N","hasPassword":1}}}"""));
        Assert.Equal(new JoinTarget("7", "N", true), await JoinService.FindTargetAsync(http, Url, _ => Task.FromResult<JoinTarget?>(FromEa), default));
    }

    [Fact]
    public async Task A_server_without_a_page_comes_from_eas_list_without_retries()
    {
        using var answers = new Answers(HttpStatusCode.UnprocessableEntity, """{"type":"error","message":"SERVER_INFO_NOT_FOUND","data":{}}""");
        using var http = new HttpClient(answers);
        Assert.Equal(FromEa, await JoinService.FindTargetAsync(http, Url, _ => Task.FromResult<JoinTarget?>(FromEa), default));
        Assert.Equal(1, answers.Asked);
        Assert.Null(await JoinService.FindTargetAsync(http, Url, _ => Task.FromResult<JoinTarget?>(null), default));
    }

    [Fact]
    public async Task Another_refusal_says_battlelogs_reason()
    {
        using var http = new HttpClient(new Answers(HttpStatusCode.Forbidden, """{"message":"NOPE"}"""));
        var ex = await Assert.ThrowsAsync<BattlelogRequestException>(() => JoinService.FindTargetAsync(http, Url, null, default));
        Assert.Equal("Battlelog request failed (HTTP 403, NOPE).", ex.Message);
    }

    [Fact]
    public void Eas_list_is_searched_by_guid()
    {
        var servers = new[] { new BlazeServer(4223558, "27BB8E9A", "Metro", 64, []) { Password = true } };
        Assert.Equal(new JoinTarget("4223558", "Metro", true), ServerBrowser.JoinTargetIn(servers, "27bb8e9a"));
        Assert.Null(ServerBrowser.JoinTargetIn(servers, "other"));
    }
}
