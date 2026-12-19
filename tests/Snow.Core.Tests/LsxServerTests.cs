using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using Snow.LocalServer.Lsx;
using Xunit;

namespace Snow.Core.Tests;

public sealed class LsxServerTests : IDisposable
{
    private readonly LsxServer _server;
    private readonly int _port;

    public LsxServerTests()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        _port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _server = new LsxServer(new LsxAccount
        {
            GetAuthTokenAsync = () => Task.FromResult("tok&<en>"),
            GetAuthCodeAsync = client => client == "FAILS"
                ? Task.FromException<string>(new InvalidOperationException("token refresh failed"))
                : Task.FromResult("code-for-" + client),
            IsOnlineAsync = () => Task.FromResult(false),
            GetLanguage = _ => "de_DE",
        });
        _server.Start(_port);
    }

    public void Dispose() => _server.Dispose();

    [Theory]
    [InlineData("3")]
    [InlineData("2")]
    public async Task A_game_gets_through_the_handshake_and_its_answers(string version)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _port);
        var stream = client.GetStream();

        var challenge = XElement.Parse(await Read(stream)).Element("Event")!.Element("Challenge")!;
        const string gameKey = "0123456789abcdef0123456789abcdef";
        await Write(stream, new XElement("LSX", new XElement("Request", new XAttribute("recipient", "EALS"), new XAttribute("id", "1"),
            new XElement("ChallengeResponse", new XAttribute("response", LsxCipher.ChallengeAnswer((string)challenge.Attribute("key")!)),
                new XAttribute("key", gameKey), new XAttribute("version", version),
                new XElement("ContentId", "1007968"), new XElement("Language", "de_DE")))).ToString(SaveOptions.DisableFormatting));

        var accepted = XElement.Parse(await Read(stream)).Element("Response")!;
        Assert.Equal("1", (string?)accepted.Attribute("id"));
        var answer = (string)accepted.Element("ChallengeAccepted")!.Attribute("response")!;
        Assert.Equal(LsxCipher.ChallengeAnswer(gameKey), answer);
        var key = LsxCipher.MakeKey(version == "2" ? (ushort)0 : (ushort)((answer[0] << 8) | answer[1]));

        Task Send(string id, XElement request) =>
            Write(stream, LsxCipher.Encrypt(new XElement("LSX", new XElement("Request", new XAttribute("recipient", "EbisuSDK"),
                new XAttribute("id", id), request)).ToString(SaveOptions.DisableFormatting), key));

        async Task<XElement> Ask(string id, XElement request)
        {
            await Send(id, request);
            var response = XElement.Parse(LsxCipher.Decrypt(await Read(stream), key)).Element("Response")!;
            Assert.Equal(id, (string?)response.Attribute("id"));
            return response.Elements().Single();
        }

        Assert.Equal(28, (await Ask("2", new XElement("GetConfig"))).Elements("Service").Count());
        Assert.Equal("tok&<en>", (string?)(await Ask("3", new XElement("GetAuthToken"))).Attribute("value"));
        Assert.Equal("code-for-GOS", (string?)(await Ask("4", new XElement("GetAuthCode", new XAttribute("ClientId", "GOS")))).Attribute("value"));
        Assert.Equal("0", (string?)(await Ask("5", new XElement("GetInternetConnectedState"))).Attribute("connected"));
        Assert.Equal("de_DE", (string?)(await Ask("6", new XElement("GetSettings"))).Attribute("Language"));

        await Send("7", new XElement("GetAuthCode", new XAttribute("ClientId", "FAILS")));
        Assert.Equal(28, (await Ask("8", new XElement("GetConfig"))).Elements("Service").Count());
    }

    [Fact]
    public async Task Each_connection_gets_its_own_challenge_and_only_its_answer_passes()
    {
        using var first = new TcpClient();
        using var second = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, _port);
        await second.ConnectAsync(IPAddress.Loopback, _port);
        var firstKey = (string)XElement.Parse(await Read(first.GetStream())).Element("Event")!.Element("Challenge")!.Attribute("key")!;
        var secondKey = (string)XElement.Parse(await Read(second.GetStream())).Element("Event")!.Element("Challenge")!.Attribute("key")!;

        Assert.Matches("^[0-9a-f]{32}$", firstKey);
        Assert.NotEqual(firstKey, secondKey);

        string Hello(string challengeKey) => new XElement("LSX", new XElement("Request", new XAttribute("recipient", "EALS"), new XAttribute("id", "1"),
            new XElement("ChallengeResponse", new XAttribute("response", LsxCipher.ChallengeAnswer(challengeKey)),
                new XAttribute("key", "0123456789abcdef0123456789abcdef"), new XAttribute("version", "3"),
                new XElement("ContentId", "1007968")))).ToString(SaveOptions.DisableFormatting);

        await Write(first.GetStream(), Hello(firstKey));
        Assert.NotNull(XElement.Parse(await Read(first.GetStream())).Element("Response")!.Element("ChallengeAccepted"));

        await Write(second.GetStream(), Hello(firstKey));
        Assert.Equal("", await Read(second.GetStream()));
    }

    private static async Task<string> Read(NetworkStream stream)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (await stream.ReadAsync(one, timeout.Token) > 0 && one[0] != 0) bytes.Add(one[0]);
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    [Fact]
    public void UnknownRequests_HideSecrets()
    {
        var request = XElement.Parse("""<StartGame GameId="1" AuthCode="abc" CommandLine="-gameId 5"><Token>xyz</Token></StartGame>""");
        var shown = LsxServer.Redacted(request).ToString(SaveOptions.DisableFormatting);
        Assert.DoesNotContain("abc", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("xyz", shown, StringComparison.Ordinal);
        Assert.Contains("-gameId 5", shown, StringComparison.Ordinal);
        Assert.Contains("abc", request.ToString(), StringComparison.Ordinal);
    }

    private static Task Write(NetworkStream stream, string text) => stream.WriteAsync(Encoding.UTF8.GetBytes(text + "\0")).AsTask();
}
