using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Snow.App;
using Snow.Content.Servers;
using Snow.Core.Battlelog;

namespace Snow.Core.Tests;

public class BlazeServerListTests
{
    private static byte[] Certificate(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Blaze", name + ".der"));

    [Theory]
    [InlineData("diceprodblapp-08", "diceprodblapp-08.ea.com")]
    [InlineData("gosredirector", "gosredirector.ea.com")]
    public void Otg3_TrustsEasCertificates_ForTheirHostWhileValid(string file, string host)
    {
        using var certificate = X509CertificateLoader.LoadCertificate(Certificate(file));
        var during = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.True(BlazeAuthority.Otg3.Trusts(certificate, host, during));
        Assert.False(BlazeAuthority.Otg3.Trusts(certificate, "example.com", during));
        Assert.False(BlazeAuthority.Otg3.Trusts(certificate, host, new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public async Task WhileTheGameRuns_SnowDoesNotSignIn()
    {
        var asked = 0;
        Task<string?> Code(CancellationToken token) { asked++; return Task.FromResult<string?>(null); }
        Task<Bf3SignIn?> SignIn(CancellationToken token) { asked++; return Task.FromResult<Bf3SignIn?>(null); }
        BlazeServerList[] lists = [BlazeServerList.Bf3(SignIn, () => true), BlazeServerList.Bf4(Code, () => true), BlazeServerList.Bfh(Code, () => true)];
        foreach (var list in lists)
        {
            using (list) Assert.Contains("is running", (await Assert.ThrowsAsync<BlazeException>(() => list.ListAsync())).Message);
        }
        Assert.Equal(0, asked);
    }

    [Fact]
    public void Otg3_RejectsATamperedOrSelfSignedCertificate()
    {
        var der = Certificate("diceprodblapp-08");
        der[200] ^= 1;
        Assert.False(BlazeAuthority.Otg3.Signed(der));
        using var key = RSA.Create(2048);
        using var own = new CertificateRequest("CN=diceprodblapp-08.ea.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        Assert.False(BlazeAuthority.Otg3.Trusts(own, "diceprodblapp-08.ea.com", DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("gos-diceprodblapp-06", "diceprodblapp-06.ea.com")]
    [InlineData("gos-diceprodblapp-08", "diceprodblapp-08.ea.com")]
    public void Gos2013_TrustsBf4AndHardlineCertificates_AndOtg3DoesNot(string file, string host)
    {
        using var certificate = X509CertificateLoader.LoadCertificate(Certificate(file));
        var during = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.True(BlazeAuthority.Gos2013.Trusts(certificate, host, during));
        Assert.False(BlazeAuthority.Gos2013.Trusts(certificate, "diceprodblapp-09.ea.com", during));
        Assert.False(BlazeAuthority.Otg3.Trusts(certificate, host, during));
        var tampered = Certificate(file);
        tampered[200] ^= 1;
        Assert.False(BlazeAuthority.Gos2013.Signed(tampered));
    }

    [Fact]
    public void Ssl3_PrimitivesMatchKnownAnswers()
    {
        var data = "Plaintext"u8.ToArray();
        new Rc4("Key"u8).Apply(data);
        Assert.Equal("bbf316e8d940af0ad3", Convert.ToHexStringLower(data));
        var derived = Ssl3Connection.Derive(Enumerable.Range(0, 48).Select(i => (byte)i).ToArray(),
            Enumerable.Range(100, 32).Select(i => (byte)i).ToArray(), Enumerable.Range(200, 32).Select(i => (byte)i).ToArray(), 64);
        Assert.Equal("86176de8232939833297d4f3e580298523abef5af435fc138a364af044baf1b9a02c03f14297a9ca89290cea0161b3a4b556473ab6b1874860bb85a1a25e59fa",
            Convert.ToHexStringLower(derived));
        Assert.Equal("b79861f18b4c33440419dd05bdfe187d",
            Convert.ToHexStringLower(Ssl3Connection.Mac(Enumerable.Range(0, 16).Select(i => (byte)i).ToArray(), 7, 23, "hello blaze"u8)));
    }

    [Fact]
    public async Task Ssl3_HandshakesAndExchangesData_WithAnSsl3Server()
    {
        using var server = new FakeSsl3Server(lieInFinished: false);
        await using var connection = await Ssl3Connection.OpenAsync("127.0.0.1", server.Port, _ => true, CancellationToken.None);
        var request = Enumerable.Range(0, 40000).Select(i => (byte)i).ToArray();
        await connection.WriteAsync(request, CancellationToken.None);
        Assert.Equal(request, await connection.ReadExactlyAsync(request.Length, CancellationToken.None));
    }

    [Fact]
    public async Task Ssl3_RefusesAnUntrustedCertificateOrAWrongFinished()
    {
        using (var untrusted = new FakeSsl3Server(lieInFinished: false))
            await Assert.ThrowsAsync<AuthenticationException>(() => Ssl3Connection.OpenAsync("127.0.0.1", untrusted.Port, _ => false, CancellationToken.None));
        using var liar = new FakeSsl3Server(lieInFinished: true);
        await Assert.ThrowsAsync<AuthenticationException>(() => Ssl3Connection.OpenAsync("127.0.0.1", liar.Port, _ => true, CancellationToken.None));
    }

    [Fact]
    public void Fire1_FramesAndReadsHeaders()
    {
        var frame = Fire1Connection.Frame(4, 103, 9, [1, 2, 3]);
        Assert.Equal("000300040067000000000009010203", Convert.ToHexStringLower(frame));
        var header = Fire1Connection.Header.Read(Convert.FromHexString("1234000400c9000d20100005"));
        Assert.Equal((0x1234, (ushort)4, (ushort)201, (ushort)13, 2, true, (ushort)5),
            (header.Length, header.Component, header.Command, header.Error, header.Kind, header.Extended, header.Number));
    }

    [Fact]
    public void Fire2_FramesAndReadsHeaders()
    {
        var frame = Fire2Connection.Frame(0x23, 10, 0x010203, [9]);
        Assert.Equal("0000000100000023000a01020300000009", Convert.ToHexStringLower(frame));
        var header = Fire2Connection.Header.Read(Convert.FromHexString("00010000000200040067000005400000"));
        Assert.Equal((0x10002L, (ushort)4, (ushort)103, 5, 2), (header.Length, header.Component, header.Command, header.Number, header.Kind));
    }

    [Fact]
    public async Task Fire1_KeepsNotificationsThatArriveBeforeTheReply_AndThrowsOnAnError()
    {
        var notification = new Heat2Writer().Int("DONE", 1).ToArray();
        var reply = new Heat2Writer().Int("NGD", 2).ToArray();
        var stream = new ScriptedStream(Fire1(4, 201, 0, 0x2000, 0, notification), Fire1(4, 100, 0, 0x1000, 1, reply), Fire1(1, 10, 0x4003, 0x3000, 2, []));
        var connection = new Fire1Connection(stream, "Battlefield 4's server");
        Assert.Equal(2L, (await connection.CallAsync(4, 100, [], CancellationToken.None))["NGD"]);
        var (component, command, body) = await connection.NextNotificationAsync(CancellationToken.None);
        Assert.Equal(((ushort)4, (ushort)201, 1L), (component, command, body["DONE"]));
        var refused = await Assert.ThrowsAsync<BlazeException>(() => connection.CallAsync(1, 10, [], CancellationToken.None));
        Assert.Equal(0x4003, refused.ErrorCode);
        Assert.Contains("Battlefield 4's server", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Fire2_KeepsNotificationsThatArriveBeforeTheReply_AndReadsTheErrorField()
    {
        var notification = new Heat2Writer().Int("DONE", 1).ToArray();
        var reply = new Heat2Writer().Int("NGD", 2).ToArray();
        var refusal = new Heat2Writer().Int("ERRC", 0xd0001).ToArray();
        var stream = new ScriptedStream(Fire2(4, 201, 0, 2, notification), Fire2(4, 100, 1, 1, reply), Fire2(0x23, 10, 2, 3, refusal));
        var connection = new Fire2Connection(stream, "Battlefield Hardline's server");
        Assert.Equal(2L, (await connection.CallAsync(4, 100, [], CancellationToken.None))["NGD"]);
        Assert.Equal((ushort)201, (await connection.NextNotificationAsync(CancellationToken.None)).Command);
        Assert.Equal(0xd0001, (await Assert.ThrowsAsync<BlazeException>(() => connection.CallAsync(0x23, 10, [], CancellationToken.None))).ErrorCode);
        Assert.Equal("00000000000000040064000001000000", Convert.ToHexStringLower(stream.Written[0][..16]));
    }

    private static byte[] Fire1(ushort component, ushort command, ushort error, ushort type, ushort number, byte[] body)
    {
        var header = new byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header, (ushort)body.Length);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), component);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), command);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6), error);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(8), type);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(10), number);
        return [.. header, .. body];
    }

    private static byte[] Fire2(ushort component, ushort command, int number, int kind, byte[] body)
    {
        var frame = Fire2Connection.Frame(component, command, number, body);
        frame[13] = (byte)(kind << 5);
        return frame;
    }

    private sealed class ScriptedStream(params byte[][] replies) : IBlazeStream
    {
        private readonly Queue<byte> _incoming = new(replies.SelectMany(r => r));

        public List<byte[]> Written { get; } = [];

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            Written.Add(data.ToArray());
            return Task.CompletedTask;
        }

        public Task<byte[]> ReadExactlyAsync(int count, CancellationToken cancellationToken) =>
            _incoming.Count < count ? throw new EndOfStreamException() : Task.FromResult(Enumerable.Range(0, count).Select(_ => _incoming.Dequeue()).ToArray());

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public void Heat2_SkipsTheMarkerBeforeAStruct_AndWritesNestedStructs()
    {
        var inner = new Heat2Writer().String("CFID", "BlazeSDK").ToArray();
        var marked = new Heat2Writer().ToArray().Concat(Heat2Writer.EncodeTag("FCCR")).Append((byte)3).Append((byte)2).Concat(inner).Append((byte)0).ToArray();
        Assert.Equal("BlazeSDK", ((Dictionary<string, object?>)Heat2Reader.Read(marked)["FCCR"]!)["CFID"]);
        var written = Heat2Reader.Read(new Heat2Writer().Struct("FCCR", new Heat2Writer().String("CFID", "BlazeSDK")).Int("TYPE", 2).ToArray());
        Assert.Equal("BlazeSDK", ((Dictionary<string, object?>)written["FCCR"]!)["CFID"]);
        Assert.Equal(2L, written["TYPE"]);
    }

    [Fact]
    public void ReadInstance_TakesTheRedirectorsAddress()
    {
        var reply = new Dictionary<string, object?>
        {
            ["ADDR"] = new Dictionary<string, object?> { ["VALU"] = new Dictionary<string, object?> { ["HOST"] = "diceprodblapp-08.ea.com", ["IP"] = 1L, ["PORT"] = 10245L } },
        };
        Assert.Equal(("diceprodblapp-08.ea.com", 10245), BlazeRedirector.ReadInstance(reply));
        Assert.Null(BlazeRedirector.ReadInstance(new Dictionary<string, object?>()));
    }

    [Fact]
    public void ReadGames_TakesEveryListedGameAndItsQueue()
    {
        var update = new Dictionary<string, object?>
        {
            ["UPDT"] = new List<object?>
            {
                new Dictionary<string, object?> { ["GAM"] = new Dictionary<string, object?> { ["GID"] = 7L } },
                new Dictionary<string, object?> { ["FIT"] = 0L },
                new Dictionary<string, object?> { ["GAM"] = new Dictionary<string, object?> { ["GID"] = 9L, ["QCNT"] = 4L } },
            },
        };
        Assert.Equal(new[] { (7L, 0), (9L, 4) }, BlazeServerList.ReadGames(update));
    }

    internal static Dictionary<string, object?> FullGameData() => new()
    {
        ["LGAM"] = new List<object?>
        {
            new Dictionary<string, object?>
            {
                ["GAME"] = new Dictionary<string, object?>
                {
                    ["GID"] = 4222486L, ["PGID"] = "8D35DD65-7123-4500-AA70-D91E074754F1", ["GNAM"] = "Private Metro", ["CAP"] = new List<object?> { 32L, 0L }, ["QCAP"] = 10L,
                    ["ATTR"] = new Dictionary<object, object?>
                    {
                        ["level"] = "MP_Subway", ["mode"] = "ConquestLarge", ["secret"] = "x", ["punkbuster"] = "YES", ["region"] = "EU", ["country"] = "DE", ["preset"] = "HARDCORE",
                    },
                },
                ["PROS"] = new List<object?>
                {
                    Player("Ann", 1, 4), Player("Ben", 2, 4), Player("Cid", 3, 2), Player("Dee", 4, 0), Player("Eve", 5, 0), Player("Fay", 6, 1),
                },
            },
            new Dictionary<string, object?> { ["GAME"] = new Dictionary<string, object?> { ["GID"] = 5L, ["GNAM"] = "No Battlelog id" } },
        },
    };

    private static Dictionary<string, object?> Player(string name, long id, long state, long team = 65535) => new()
    {
        ["NAME"] = name, ["PID"] = id, ["STAT"] = state, ["TIDX"] = team, ["PATT"] = new Dictionary<object, object?> { ["premium"] = "true" },
    };

    [Fact]
    public void ReadServers_TakesAttributesAndCountsPlayersByState()
    {
        var server = Assert.Single(BlazeServerList.ReadServers(FullGameData()));
        Assert.Equal((4222486L, "8d35dd65-7123-4500-aa70-d91e074754f1", "Private Metro", 32), (server.GameId, server.Guid, server.Name, server.MaxPlayers));
        Assert.Equal(("MP_Subway", "ConquestLarge", true, (bool?)true, "EU", "DE", "HARDCORE", 10),
            (server.Map, server.Mode, server.Password, server.PunkBuster, server.Region, server.Country, server.Preset, server.QueueSlots));
        Assert.Equal((2, 1, 2, 1), (server.Playing, server.Joining, server.Reserved, server.Queued));
        Assert.All(server.Players, p => Assert.Equal(0, p.Team));
    }

    private static Dictionary<string, object?> Bf4GameData() => new()
    {
        ["LGAM"] = new List<object?>
        {
            new Dictionary<string, object?>
            {
                ["GAME"] = new Dictionary<string, object?>
                {
                    ["GID"] = 18014398529846631L, ["PGID"] = "28773ABE-E620-4D36-9512-C6F4B128F0AD", ["GNAM"] = "Locker 24/7", ["CAP"] = new List<object?> { 66L, 0L, 3L, 1L },
                    ["QCAP"] = 20L, ["TIDS"] = new List<object?> { 65534L },
                    ["RNFO"] = new Dictionary<string, object?>
                    {
                        ["CRIT"] = new Dictionary<object, object?>
                        {
                            ["commander"] = new Dictionary<string, object?> { ["RCAP"] = 2L },
                            ["soldier"] = new Dictionary<string, object?> { ["RCAP"] = 64L },
                        },
                    },
                    ["ATTR"] = new Dictionary<object, object?>
                    {
                        ["level"] = "MP_Prison", ["mode"] = "ConquestLarge", ["secret"] = "", ["punkbuster"] = "NO", ["fairfight"] = "YES", ["servertype"] = "RANKED",
                        ["tickRate"] = "60", ["preset"] = "NORMAL", ["region"] = "NAm", ["country"] = "US",
                    },
                },
                ["PROS"] = new List<object?>
                {
                    Player("Ann", 1, 4, 0), Player("Ben", 2, 4, 0), With(Player("Cid", 3, 4, 0), "ROLE", "commander"), Player("Dee", 4, 0, 0),
                },
            },
        },
    };

    private static Dictionary<string, object?> With(Dictionary<string, object?> entry, string key, object value)
    {
        entry[key] = value;
        return entry;
    }

    [Fact]
    public void ReadServers_TakesBf4sRolesSlotsAndRules_WithoutInventingTeams()
    {
        var server = Assert.Single(BlazeServerList.ReadServers(Bf4GameData()));
        Assert.Equal(("28773abe-e620-4d36-9512-c6f4b128f0ad", 64, 2, 4, 20), (server.Guid, server.MaxPlayers, server.CommanderSlots, server.SpectatorSlots, server.QueueSlots));
        Assert.Equal((2, 1, 1), (server.Playing, server.Commanders, server.Reserved));
        Assert.Equal(5, (server with { InQueue = 5 }).Queued);
        Assert.Equal(((bool?)true, (bool?)true, (bool?)false, (int?)60, false), (server.Ranked, server.FairFight, server.PunkBuster, server.TickRate, server.Password));
        Assert.All(server.Players, p => Assert.Equal(0, p.Team));
        Assert.True(server.Players.Single(p => p.Name == "Cid").Commander);
    }

    [Fact]
    public void ReadServers_UsesTheFirstCapacity_WhenAGameHasNoRoles()
    {
        var data = Bf4GameData();
        var game = (Dictionary<string, object?>)((Dictionary<string, object?>)((List<object?>)data["LGAM"]!)[0]!)["GAME"]!;
        game.Remove("RNFO");
        ((Dictionary<object, object?>)game["ATTR"]!)["servertype"] = "PRIVATE";
        var server = Assert.Single(BlazeServerList.ReadServers(data));
        Assert.Equal((66, 0, (bool?)null), (server.MaxPlayers, server.CommanderSlots, server.Ranked));
    }

    [Fact]
    public void Merge_GivesBf4ServersFromBlaze_TheirCommandersAndRules()
    {
        var s = Assert.Single(ServerBrowser.Merge("bf4", [], BlazeServerList.ReadServers(Bf4GameData())));
        Assert.Equal((2, 64, ((int, int)?)(1, 2), (int?)4, (int?)20), (s.Players, s.MaxPlayers, s.Commanders, s.SpectatorSlots, s.QueueSlots));
        Assert.Equal(((int?)60, (bool?)true, (bool?)true, "Normal"), (s.TickRate, s.FairFight, s.Ranked, s.Preset));
    }

    [Fact]
    public void Merge_AddsPrivateServersFromBlaze_AndCountsOnlyConnectedPlayers()
    {
        var blaze = BlazeServerList.ReadServers(FullGameData());
        var s = Assert.Single(ServerBrowser.Merge("bf3", [], blaze));
        Assert.Equal(("8d35dd65-7123-4500-aa70-d91e074754f1", ServerIdKind.Guid, "4222486"), (s.Id, s.IdKind, s.GameId));
        Assert.Equal((2, 32, 1, (int?)2, true), (s.Players, s.MaxPlayers, s.Queue, s.Reserved, s.Password));
        Assert.Equal(("Hardcore", "MP_Subway", (bool?)true), (s.Preset, s.Map, s.PunkBuster));
        Assert.Equal(ServerSource.Blaze, s.Sources);
        Assert.True(ServerBrowser.CanJoin(s));
    }

    [Fact]
    public void Merge_KeepsBflistsCount_AndTakesTheQueueFromBlaze()
    {
        var blaze = BlazeServerList.ReadServers(FullGameData());
        var guid = blaze[0].Guid;
        var fromBflist = Assert.Single(ServerBrowser.Merge("bf3",
            [new BflistServer(guid, "1.2.3.4", 25200, "Metro", 3, 32, "MP_Subway", "Operation Metro", "ConquestLarge", false, true, true, "EU", "DE", [])], blaze));
        Assert.Equal((3, 1, (int?)2, "4222486", true), (fromBflist.Players, fromBflist.Queue, fromBflist.Reserved, fromBflist.GameId, fromBflist.Password));
        Assert.Equal(ServerSource.Bflist | ServerSource.Blaze, fromBflist.Sources);
    }

    [Fact]
    public void WithBlazeStates_AddsWaitingPlayers_AndLabelsBattlelogsRoster()
    {
        var blaze = BlazeServerList.ReadServers(FullGameData())[0].Players;
        var teamed = new[] { new ServerPlayer("Ann", 1, null, 10, 1, 0, 30) { PersonaId = "1" }, new ServerPlayer("Ben", 2, null, 5, 0, 1, 40) { PersonaId = "2" } };
        var withTeams = ServerBrowser.WithBlazeStates(teamed, blaze);
        Assert.Equal(new[] { "Ann", "Ben", "Cid", "Dee", "Eve", "Fay" }, withTeams.Select(p => p.Name));
        Assert.Equal(new[] { PlayerState.Playing, PlayerState.Playing, PlayerState.Joining, PlayerState.Reserved, PlayerState.Reserved, PlayerState.Queued },
            withTeams.Select(p => p.State));

        var roster = new[] { new ServerPlayer("Ann", 0, null, 0, 0, 0, null) { State = PlayerState.TeamUnknown, PersonaId = "1", ClanTag = "X" },
            new ServerPlayer("Dee", 0, null, 0, 0, 0, null) { State = PlayerState.TeamUnknown, PersonaId = "4" } };
        var labelled = ServerBrowser.WithBlazeStates(roster, blaze);
        Assert.Equal((PlayerState.TeamUnknown, "X"), (labelled[0].State, labelled[0].ClanTag));
        Assert.Equal(PlayerState.Reserved, labelled[1].State);
        Assert.Equal(new[] { "Ann", "Dee", "Cid", "Eve", "Fay" }, labelled.Select(p => p.Name));

        var alone = ServerBrowser.WithBlazeStates([], blaze);
        Assert.Equal(2, alone.Count(p => p.State == PlayerState.TeamUnknown));
    }

    [Fact]
    public void ReadLoginToken_UnwrapsBattlelogsJsonp()
    {
        Assert.Equal("tok", BattlelogSession.ReadLoginToken("""({"type":"success","data":{"encryptedToken":"tok","authCode":"a"}});"""));
        Assert.Null(BattlelogSession.ReadLoginToken("""{"type":"error","data":null}"""));
        Assert.Null(BattlelogSession.ReadLoginToken("<html>"));
    }

    private sealed class FakeSsl3Server : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly bool _lie;
        private readonly Task _run;

        public FakeSsl3Server(bool lieInFinished)
        {
            _lie = lieInFinished;
            _listener.Start();
            _run = Task.Run(RunAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        private async Task RunAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            using var key = RSA.Create(2048);
            using var certificate = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            var transcript = new List<byte>();
            try
            {
                var hello = await ReadHandshakeAsync(stream, transcript);
                var clientRandom = hello[6..38];
                var serverRandom = RandomNumberGenerator.GetBytes(32);
                var der = certificate.RawData;
                byte[] Message(byte type, byte[] body) => [type, (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body];
                var flight = Message(2, [3, 0, .. serverRandom, 0, 0, 4, 0])
                    .Concat(Message(11, [.. Length3(der.Length + 3), .. Length3(der.Length), .. der])).Concat(Message(14, [])).ToArray();
                transcript.AddRange(flight);
                await WriteAsync(stream, 22, flight);
                var exchange = await ReadHandshakeAsync(stream, transcript);
                var preMaster = key.Decrypt(exchange[4..], RSAEncryptionPadding.Pkcs1);
                var master = Ssl3Connection.Derive(preMaster, clientRandom, serverRandom, 48);
                var keys = Ssl3Connection.Derive(master, serverRandom, clientRandom, 64);
                var (_, change) = await ReadRecordAsync(stream);
                Assert.Equal(new byte[] { 1 }, change);
                var fromClient = new Rc4(keys.AsSpan(32, 16));
                var toClient = new Rc4(keys.AsSpan(48, 16));
                var expected = Ssl3Connection.Finished(master, transcript.ToArray(), "CLNT"u8);
                var (_, finishedRecord) = await ReadRecordAsync(stream);
                fromClient.Apply(finishedRecord);
                Assert.Equal(Message(20, expected), finishedRecord[..^16]);
                transcript.AddRange(finishedRecord[..^16]);
                await WriteAsync(stream, 20, [1]);
                var serverFinished = Ssl3Connection.Finished(master, transcript.ToArray(), "SRVR"u8);
                if (_lie) serverFinished[0] ^= 1;
                ulong sequence = 0;
                async Task SendAsync(byte type, byte[] data)
                {
                    byte[] payload = [.. data, .. Ssl3Connection.Mac(keys[16..32], sequence++, type, data)];
                    toClient.Apply(payload);
                    await WriteAsync(stream, type, payload);
                }
                await SendAsync(22, Message(20, serverFinished));
                var echoed = new List<byte>();
                while (echoed.Count < 40000)
                {
                    var (_, record) = await ReadRecordAsync(stream);
                    fromClient.Apply(record);
                    echoed.AddRange(record[..^16]);
                }
                for (var offset = 0; offset < echoed.Count; offset += 7000)
                    await SendAsync(23, echoed.Skip(offset).Take(7000).ToArray());
                await Task.Delay(200);
            }
            catch (IOException) { }
        }

        private static byte[] Length3(int length) => [(byte)(length >> 16), (byte)(length >> 8), (byte)length];

        private static async Task<byte[]> ReadHandshakeAsync(NetworkStream stream, List<byte> transcript)
        {
            var (type, data) = await ReadRecordAsync(stream);
            Assert.Equal(22, type);
            transcript.AddRange(data);
            return data;
        }

        private static async Task<(byte Type, byte[] Data)> ReadRecordAsync(NetworkStream stream)
        {
            var header = new byte[5];
            await stream.ReadExactlyAsync(header);
            var data = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(3))];
            await stream.ReadExactlyAsync(data);
            return (header[0], data);
        }

        private static async Task WriteAsync(NetworkStream stream, byte type, byte[] data)
        {
            byte[] header = [type, 3, 0, (byte)(data.Length >> 8), (byte)data.Length];
            await stream.WriteAsync(header.Concat(data).ToArray());
        }

        public void Dispose()
        {
            _listener.Stop();
            try { _run.Wait(TimeSpan.FromSeconds(5)); } catch (AggregateException) { }
            _listener.Dispose();
        }
    }
}
