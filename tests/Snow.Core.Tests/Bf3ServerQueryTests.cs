using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using Snow.Content.Servers;

namespace Snow.Core.Tests;

public sealed class Bf3ServerQueryTests
{
    private sealed class Reply
    {
        private readonly List<byte> _bytes = [];

        public Reply U8(int value) { _bytes.Add((byte)value); return this; }
        public Reply U16(int value) { Span<byte> b = stackalloc byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)value); _bytes.AddRange(b.ToArray()); return this; }
        public Reply U32(uint value) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, value); _bytes.AddRange(b.ToArray()); return this; }
        public Reply U64(ulong value) { Span<byte> b = stackalloc byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, value); _bytes.AddRange(b.ToArray()); return this; }
        public Reply Str(string value) { var b = Encoding.UTF8.GetBytes(value); U8(b.Length); _bytes.AddRange(b); return this; }
        public Reply Player(ulong persona, string name, string tag, int rank, uint score, int kills, int deaths, int squad) =>
            U64(persona).Str(name).Str(tag).U8(rank).U32(score).U16(kills).U16(deaths).U8(squad);
        public byte[] Bytes => [.. _bytes];
    }

    private static Reply Start(string mode) => new Reply().U8(7).U8(1).U64(12607087).Str(mode).U8(0);

    [Fact]
    public void A_conquest_answer_becomes_the_plugins_json()
    {
        var reply = Start("ConquestSmall").U8(10).U8(1).U16(1996).U16(2001).U8(2).U16(2001).U16(2001)
            .Str("Levels/MP_Subway/MP_Subway").U8(32).U8(1)
            .U8(2).U8(1).U8(1).U8(1).U8(1).U8(2)
            .Player(1, "Joining", "", 10, 0, 0, 0, 0)
            .Player(2, "Alpha", "TAG", 145, 510, 7, 3, 1)
            .Player(3, "Bravo", "", 58, 200, 1, 2, 2);

        var json = Bf3ServerQuery.Parse(reply.Bytes);

        Assert.Equal("SUCCESS", (string?)json["status"]);
        Assert.Equal("12607087", (string?)json["gameId"]);
        Assert.Equal("ConquestSmall", (string?)json["gameMode"]);
        Assert.Equal("Levels/MP_Subway/MP_Subway", (string?)json["currentMap"]);
        Assert.Equal(32, (int?)json["maxPlayers"]);
        Assert.Equal(1, (int?)json["waitingPlayers"]);
        Assert.Equal(1996, (int?)json["conquest"]!["1"]!["tickets"]);
        Assert.Equal(2001, (int?)json["conquest"]!["1"]!["ticketsMax"]);
        Assert.Equal(2, (int?)json["teamInfo"]!["2"]!["faction"]);
        var alpha = json["teamInfo"]!["1"]!["players"]!["2"]!;
        Assert.Equal(("Alpha", "TAG", 145, 510L, 7, 3, 1),
            ((string?)alpha["name"], (string?)alpha["tag"], (int)alpha["rank"]!, (long)alpha["score"]!, (int)alpha["kills"]!, (int)alpha["deaths"]!, (int)alpha["squad"]!));
        Assert.Equal("Joining", (string?)json["teamInfo"]!["0"]!["players"]!["1"]!["name"]);
    }

    [Fact]
    public void Rush_reports_attacker_tickets_and_defender_bases()
    {
        var reply = Start("RushLarge").U8(8).U8(1).U8(2).U16(61).U16(75).U8(4).U8(5)
            .Str("Levels/MP_013/MP_013").U8(32).U8(0).U8(2).U8(0).U8(0).U8(0).U8(1).U8(2);

        var rush = Bf3ServerQuery.Parse(reply.Bytes)["rush"]!;

        Assert.Equal(61, (int?)rush["attackers"]!["tickets"]);
        Assert.Equal(4, (int?)rush["defenders"]!["bases"]);
        Assert.Equal(2, (int?)rush["defenders"]!["team"]);
    }

    [Fact]
    public void Team_deathmatch_counts_kills()
    {
        var reply = Start("TeamDeathMatch").U8(10).U8(1).U16(12).U16(100).U8(2).U16(30).U16(100)
            .Str("Levels/MP_017/MP_017").U8(48).U8(0).U8(2).U8(0).U8(0).U8(0).U8(1).U8(2);

        var json = Bf3ServerQuery.Parse(reply.Bytes);

        Assert.Equal(30, (int?)json["deathmatch"]!["2"]!["kills"]);
        Assert.Null(json["conquest"]);
    }

    [Fact]
    public void An_unknown_mode_is_skipped_by_its_length()
    {
        var reply = Start("SomethingNew").U8(3).U8(9).U8(9).U8(9)
            .Str("Levels/X/X").U8(16).U8(0).U8(1).U8(0).U8(1).U8(1)
            .Player(5, "Solo", "", 1, 0, 0, 0, 0);

        Assert.Equal("Solo", (string?)Bf3ServerQuery.Parse(reply.Bytes)["teamInfo"]!["1"]!["players"]!["5"]!["name"]);
    }

    [Fact]
    public void A_cut_off_answer_is_refused()
    {
        var bytes = Start("ConquestLarge").U8(0).Str("Levels/MP_007/MP_007").U8(64).Bytes;

        Assert.Throws<FormatException>(() => Bf3ServerQuery.Parse(bytes));
    }

    [Fact]
    public void The_challenge_carries_the_game_id_big_endian()
    {
        var packet = Bf3ServerQuery.ChallengeRequest(0x805E7A);

        Assert.Equal("FFFFFFFF51505F0000000000805E7A", Convert.ToHexString(packet));
        Assert.Equal("FFFFFFFF51505F0000000000805E7A01020304", Convert.ToHexString(Bf3ServerQuery.QueryRequest(0x805E7A, [1, 2, 3, 4])));
    }

    [Fact]
    public void The_live_answer_fills_the_server_page_players_and_tickets()
    {
        var reply = Start("ConquestLarge").U8(10).U8(1).U16(300).U16(400).U8(2).U16(350).U16(400)
            .Str("Levels/MP_007/MP_007").U8(64).U8(0)
            .U8(2).U8(1).U8(1).U8(0).U8(1).U8(2)
            .Player(1, "Joining", "", 3, 0, 0, 0, 0)
            .Player(2, "Alpha", "TAG", 145, 510, 7, 3, 3);

        var (players, tickets, maxPlayers) = Snow.App.ServerBrowser.ReadLive(Bf3ServerQuery.Parse(reply.Bytes));

        Assert.Equal(64, maxPlayers);
        Assert.Equal([300, 350], tickets);
        var alpha = players.Single(p => p.Name == "Alpha");
        Assert.Equal((1, "Charlie", 510, 7, 3, 145, "TAG", "2"), (alpha.Team, alpha.Squad, alpha.Score, alpha.Kills, alpha.Deaths, alpha.Rank, alpha.ClanTag, alpha.PersonaId));
        Assert.Equal(0, players.Single(p => p.Name == "Joining").Team);
    }

    [Theory]
    [InlineData("""{"context":{"server":{"gameId":4222177}}}""", 4222177UL)]
    [InlineData("""{"context":{"server":{"gameId":"12607087"}}}""", 12607087UL)]
    [InlineData("""{"context":{"server":{}}}""", null)]
    [InlineData("not json", null)]
    public void The_game_id_comes_from_the_battlelog_server_page(string page, ulong? expected) =>
        Assert.Equal(expected, Snow.App.ServerBrowser.ReadGameId(page));
}
