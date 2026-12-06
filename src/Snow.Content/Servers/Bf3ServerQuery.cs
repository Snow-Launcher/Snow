using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Snow.Content.Servers;

public static class Bf3ServerQuery
{
    private static readonly byte[] Header = [0xFF, 0xFF, 0xFF, 0xFF, (byte)'Q', (byte)'P', (byte)'_'];
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(1.5);
    private const int ChallengeTries = 2;

    private static readonly string[] TicketModes = ["Conquest", "Domination", "TankSuperiority", "AirSuperiority", "Scavenger", "Obliteration", "Chainlink"];

    public static async Task<JsonObject?> QueryAsync(IPEndPoint server, ulong gameId, CancellationToken cancellationToken = default)
    {
        using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
        var buffer = new byte[65536];
        int received = 0;
        for (var attempt = 0; attempt < ChallengeTries && received == 0; attempt++)
            received = await AskAsync(socket, server, ChallengeRequest(gameId), buffer, cancellationToken).ConfigureAwait(false);
        if (received < 4) return null;
        var challenge = buffer.AsSpan(received - 4, 4).ToArray();
        received = await AskAsync(socket, server, QueryRequest(gameId, challenge), buffer, cancellationToken).ConfigureAwait(false);
        return received == 0 ? null : Parse(buffer.AsSpan(0, received));
    }

    internal static byte[] ChallengeRequest(ulong gameId)
    {
        var packet = new byte[Header.Length + 8];
        Header.CopyTo(packet, 0);
        BinaryPrimitives.WriteUInt64BigEndian(packet.AsSpan(Header.Length), gameId);
        return packet;
    }

    internal static byte[] QueryRequest(ulong gameId, byte[] challenge) => [.. ChallengeRequest(gameId), .. challenge];

    private static async Task<int> AskAsync(Socket socket, IPEndPoint server, byte[] packet, byte[] buffer, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AnswerWithin);
        try
        {
            await socket.SendToAsync(packet, server, timeout.Token).ConfigureAwait(false);
            var result = await socket.ReceiveFromAsync(buffer, server, timeout.Token).ConfigureAwait(false);
            return result.ReceivedBytes;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return 0; }
        catch (SocketException) { return 0; }
    }

    public static JsonObject Parse(ReadOnlySpan<byte> reply)
    {
        var r = new Reader(reply.ToArray());
        var version = r.U8();
        if (version is < 3 or > 10) throw new FormatException($"Unknown query version {version}.");
        var subVersion = version > 3 ? r.U8() : 1;
        var platform = 1;
        if (version >= 9)
        {
            platform = r.U8();
            r.U64();
            r.U64();
        }
        var gameId = r.U64();
        var mode = r.Str();
        var answer = new JsonObject
        {
            ["status"] = "SUCCESS",
            ["platform"] = platform.ToString(CultureInfo.InvariantCulture),
            ["gameId"] = gameId.ToString(CultureInfo.InvariantCulture),
            ["gameMode"] = mode,
            ["mapVariant"] = r.U8(),
        };
        ReadModeScore(r, mode, answer);
        answer["currentMap"] = r.Str();
        var (roundTime, multiplier) = subVersion == 3 ? (r.U32(), r.U32()) : (0L, 0L);
        answer["roundTime"] = roundTime.ToString(CultureInfo.InvariantCulture);
        answer["defaultRoundTimeMultiplier"] = multiplier.ToString(CultureInfo.InvariantCulture);
        answer["maxPlayers"] = r.U8();
        answer["waitingPlayers"] = r.U8();
        answer["teamInfo"] = ReadTeams(r, version);
        if (!r.AtEnd) throw new FormatException("The query answer has bytes left over.");
        return answer;
    }

    private static void ReadModeScore(Reader r, string mode, JsonObject answer)
    {
        var length = r.U8();
        if (length == 0) return;
        if (TicketModes.Any(m => mode.StartsWith(m, StringComparison.Ordinal)) || mode.Contains("DeathMatch", StringComparison.OrdinalIgnoreCase))
        {
            var deathmatch = mode.Contains("DeathMatch", StringComparison.OrdinalIgnoreCase);
            var teams = new JsonObject();
            for (var i = 0; i < length / 5; i++)
            {
                var team = r.U8().ToString(CultureInfo.InvariantCulture);
                int value = r.U16(), max = r.U16();
                teams[team] = deathmatch ? new JsonObject { ["kills"] = value, ["killsMax"] = max } : new JsonObject { ["tickets"] = value, ["ticketsMax"] = max };
            }
            answer[deathmatch ? "deathmatch" : "conquest"] = teams;
        }
        else if (mode.StartsWith("Rush", StringComparison.Ordinal) || mode.StartsWith("Elimination", StringComparison.Ordinal))
        {
            int attackers = r.U8(), defenders = r.U8(), tickets = r.U16(), ticketsMax = r.U16(), bases = r.U8(), basesMax = r.U8();
            answer["rush"] = new JsonObject
            {
                ["attackers"] = new JsonObject { ["team"] = attackers, ["tickets"] = tickets, ["ticketsMax"] = ticketsMax },
                ["defenders"] = new JsonObject { ["team"] = defenders, ["bases"] = bases, ["basesMax"] = basesMax },
            };
        }
        else if (mode.StartsWith("GunMaster", StringComparison.Ordinal))
        {
            var maxLevel = r.U8();
            var levels = new JsonObject();
            for (int i = 0, n = r.U8(); i < n; i++) levels[r.U64().ToString(CultureInfo.InvariantCulture)] = r.U8();
            answer["gunMaster"] = new JsonObject { ["maxGunMasterLevel"] = maxLevel, ["players"] = levels };
        }
        else if (mode.StartsWith("CaptureTheFlag", StringComparison.Ordinal))
        {
            var teams = new JsonObject();
            for (var i = 0; i < length / 7; i++)
            {
                var team = r.U8().ToString(CultureInfo.InvariantCulture);
                teams[team] = new JsonObject { ["flags"] = r.U16(), ["flagsMax"] = r.U16(), ["roundTimeMax"] = r.U16() };
            }
            answer["captureTheFlag"] = teams;
        }
        else
        {
            r.Skip(length);
        }
    }

    private static JsonObject ReadTeams(Reader r, int version)
    {
        var last = r.U8();
        var count = last < 0x80 ? last + 1 : 0;
        var sizes = new int[count];
        for (var t = 0; t < count; t++) sizes[t] = r.U8();
        var factions = new int[count];
        for (var t = 1; t < count; t++) factions[t] = r.U8();
        var teams = new JsonObject();
        for (var t = 0; t < count; t++)
        {
            var players = new JsonObject();
            for (var p = 0; p < sizes[t]; p++)
            {
                var personaId = r.U64().ToString(CultureInfo.InvariantCulture);
                var player = new JsonObject
                {
                    ["name"] = r.Str(),
                    ["tag"] = r.Str(),
                    ["rank"] = version > 7 ? r.U16() : r.U8(),
                    ["score"] = r.U32(),
                    ["kills"] = r.U16(),
                    ["deaths"] = r.U16(),
                    ["squad"] = r.U8(),
                    ["role"] = version > 7 ? r.U8() : 1,
                };
                players[personaId] = player;
            }
            teams[t.ToString(CultureInfo.InvariantCulture)] = new JsonObject { ["faction"] = factions[t], ["players"] = players };
        }
        return teams;
    }

    private sealed class Reader(byte[] bytes)
    {
        private int _at;

        public bool AtEnd => _at == bytes.Length;

        private ReadOnlySpan<byte> Take(int count)
        {
            if (count > bytes.Length - _at) throw new FormatException("The query answer ends early.");
            var span = bytes.AsSpan(_at, count);
            _at += count;
            return span;
        }

        public void Skip(int count) => Take(count);
        public int U8() => Take(1)[0];
        public int U16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
        public long U32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));
        public ulong U64() => BinaryPrimitives.ReadUInt64BigEndian(Take(8));
        public string Str() => Encoding.UTF8.GetString(Take(U8()));
    }
}
