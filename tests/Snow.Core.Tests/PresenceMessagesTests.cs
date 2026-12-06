using Snow.Content.Social.Presence;
using Xunit;

namespace Snow.Core.Tests;

public class PresenceMessagesTests
{
    private const string Created =
        "0A25323438363138373033383A6F35336E795A733476676476554E4D6F31614B47557A316F435812430A411A8655E6CE9392C05968C267A65B60177BB6751CE7F2A42024EBC41C3DC9B93C8E6B6C75CDC7FCA466EB5415054FE2F3D1FAD08E7DB8A8654609F84FA82CAFE2CB";

    private const string FriendOnline =
        "0ADA010A0C0A0A32343237333935303739100122C7010A25323432373339353037393A79356D6C4C51644C4335546F534642356E4B677A4B5A4D64743910011A0C08ED83C2D80610F8A8ACFC02223B0A040A02454112260A2430316562303466352D616433662D376131632D666635362D3839326262323632623161341A040A025043220564652D44453A200A1A65615F6170702E70726573656E63654973496E76697369626C65120218003A210A1B65615F6170702E70726573656E6365417661696C6162696C69747912021801620C08ED83C2D80610F8A8ACFC02";

    private const string FriendOffline =
        "0A300A0C0A0A323830363630363936321A0C0882EDC1D8061098A4AAF60222121A0C0882EDC1D8061098A4AAF60222006200";

    private const string AwayInGame =
        "0AA2020A0C0A0A323438363138373033381001228F020A25323438363138373033383A434B42665547755A454F5A6F58717057564B416167353363667010011A0C08D486C2D80610FBD0B7B90122340A040A02454112260A2430316562303466352D616433662D376131632D666635362D3839326262323632623161341A040A0250433A280A1065615F6170702E70726F64756374496412140A124F46422D454153543A3130393535323637373A1E0A1A65615F6170702E70726573656E63654973496E76697369626C6512003A230A1065615F6170702E67616D655469746C65120F0A0D426174746C656669656C6420343A210A1B65615F6170702E70726573656E6365417661696C6162696C69747912021803620C08CF86C2D80610B88C9180016801";

    [Fact]
    public void ReadCreated_ReadsTheSessionAndItsToken()
    {
        var created = PresenceMessages.ReadCreated(Convert.FromHexString(Created));
        Assert.Equal("2486187038:o53nyZs4vgdvUNMo1aKGUz1oCX", created.SessionId);
        Assert.Equal(67, created.Token.Length);
        Assert.Equal("0A430A41", Convert.ToHexString(PresenceMessages.WithToken(created.Token).AsSpan(0, 4)));
    }

    [Fact]
    public void ReadNotice_ReadsAnEaAppSession()
    {
        var notice = PresenceMessages.ReadNotice(Convert.FromHexString(FriendOnline));
        Assert.NotNull(notice);
        Assert.Equal("2427395079", notice.Pd);
        Assert.True(notice.PlayerOnline);
        Assert.NotNull(notice.Session);
        Assert.True(notice.Session.Online);
        Assert.Equal("PC", notice.Session.Platform);
        Assert.Equal(1L, notice.Session.Properties["ea_app.presenceAvailability"]);
        Assert.Equal(0L, notice.Session.Properties["ea_app.presenceIsInvisible"]);

        var presence = new PresenceTracker().Apply(notice, DateTimeOffset.UnixEpoch);
        Assert.Equal(BasicPresence.Online, presence.Basic);
        Assert.Null(presence.Game);
        Assert.False(presence.InGame);
    }

    [Fact]
    public void ReadNotice_AFriendWithoutSessionsIsOffline()
    {
        var notice = PresenceMessages.ReadNotice(Convert.FromHexString(FriendOffline));
        Assert.NotNull(notice);
        Assert.Equal("2806606962", notice.Pd);
        Assert.False(notice.PlayerOnline);
        Assert.Equal(BasicPresence.Offline, new PresenceTracker().Apply(notice, DateTimeOffset.UnixEpoch).Basic);
    }

    [Fact]
    public void Tracker_ShowsTheGameAndAwayFromProperties()
    {
        var notice = PresenceMessages.ReadNotice(Convert.FromHexString(AwayInGame))!;
        var presence = new PresenceTracker().Apply(notice, DateTimeOffset.UnixEpoch);
        Assert.Equal(BasicPresence.Away, presence.Basic);
        Assert.Equal("Battlefield 4", presence.Game);
        Assert.Equal("OFB-EAST:109552677", presence.GameOfferId);
        Assert.True(presence.InGame);
    }

    [Fact]
    public void Tracker_ForgetsAClosedSessionAndKeepsTheOther()
    {
        var tracker = new PresenceTracker();
        PresenceSessionState Session(string id, bool online, long availability) => new(id, online, DateTimeOffset.UnixEpoch, "PC",
            new Dictionary<string, object> { ["ea_app.presenceAvailability"] = availability });
        tracker.Apply(new PresenceNotice("1", true, Session("a", true, 1)), DateTimeOffset.UnixEpoch);
        Assert.Equal(BasicPresence.Online, tracker.Apply(new PresenceNotice("1", true, Session("b", true, 3)), DateTimeOffset.UnixEpoch).Basic);
        Assert.Equal(BasicPresence.Away, tracker.Apply(new PresenceNotice("1", true, Session("a", false, 1)), DateTimeOffset.UnixEpoch).Basic);
        Assert.Equal(BasicPresence.Offline, tracker.Apply(new PresenceNotice("1", false, null), DateTimeOffset.UnixEpoch).Basic);
    }

    [Fact]
    public void Update_WritesTheEaAppPropertiesAndSnowsBlock()
    {
        var play = new SnowPlay("bf4", "6bf4e283-2ba7", "Core #1");
        var bytes = PresenceMessages.Update(new OwnPresence(BasicPresence.Online, "Battlefield 4", "OFB-EAST:109552677", "Core #1", play));
        var fields = ProtoReader.Fields(bytes).ToList();
        Assert.DoesNotContain(fields, f => f.Number == 1);
        var properties = fields.Where(f => f.Number == 2).ToDictionary(
            f => ProtoReader.Fields(f.Payload).First(e => e.Number == 1).AsString(),
            f => ProtoReader.Fields(ProtoReader.Fields(f.Payload).First(e => e.Number == 2).Payload).Single());
        Assert.Equal(1UL, properties["ea_app.presenceAvailability"].Varint);
        Assert.Equal(3, properties["ea_app.presenceIsInvisible"].Number);
        Assert.Equal(0UL, properties["ea_app.presenceIsInvisible"].Varint);
        Assert.Equal("Battlefield 4", properties["ea_app.gameTitle"].AsString());
        Assert.Equal("OFB-EAST:109552677", properties["ea_app.productId"].AsString());
        Assert.Equal(play, SnowPlayData.Read(properties["snow.play"].AsString()));
    }

    [Fact]
    public void Update_InvisibleAppearsOfflineAndSharesNothing()
    {
        var bytes = PresenceMessages.Update(new OwnPresence(BasicPresence.Invisible, "Battlefield 4", "OFB-EAST:109552677"));
        var fields = ProtoReader.Fields(bytes).ToList();
        Assert.Equal(1UL, fields.Single(f => f.Number == 1).Varint);
        Assert.Equal(2, fields.Count(f => f.Number == 2));
    }

    [Fact]
    public void A_console_game_session_shows_the_game_and_its_round()
    {
        var properties = new Dictionary<string, object> { ["photon_status"] = "ONLINE", ["map"] = "Iberische Offensive" };
        var ps5 = new PresenceSessionState("2289629903:x", true, DateTimeOffset.UnixEpoch, "PS5", properties,
            "PSN", "5lkt", "Iberische Offensive - Vorherrschaft", "Mittlere Spielphase - [7/16]");

        var path = Path.Combine(Path.GetTempPath(), $"snow-game-clients-{Guid.NewGuid():N}.json");
        try
        {
            var names = new GameClientNames(path);
            var unnamed = PresenceTracker.Describe("2289629903", [ps5], DateTimeOffset.UnixEpoch, names);
            Assert.True(unnamed.InGame);
            Assert.Equal("A game on PS5: Iberische Offensive - Vorherrschaft", unnamed.Game);

            names.Store("5lkt", "Battlefield™ 6");
            var presence = PresenceTracker.Describe("2289629903", [ps5], DateTimeOffset.UnixEpoch, names);

            Assert.Equal(BasicPresence.Online, presence.Basic);
            Assert.Equal("Battlefield 6", presence.GameName);
            Assert.Equal("Battlefield 6 on PS5: Iberische Offensive - Vorherrschaft", presence.Game);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_console_game_is_named_from_eas_product_catalog_and_remembered()
    {
        var response = new ProtoWriter()
            .Message(1, r => r.String(1, "Battlefield™ 6").Message(2, a => a.String(1, "game-title-logo")))
            .Message(2, p => p.Message(1, c => c.String(1, "16426154")))
            .ToArray();
        Assert.Equal("Battlefield™ 6", PresenceMessages.ReadProductName(response));
        Assert.Equal("0A060A04356C6B741205656E2D5553", Convert.ToHexString(PresenceMessages.GetProduct("5lkt", "en-US")));

        var path = Path.Combine(Path.GetTempPath(), $"snow-game-clients-{Guid.NewGuid():N}.json");
        try
        {
            new GameClientNames(path).Store("x9qz", "Need for Speed™ Unbound®");
            var names = new GameClientNames(path);
            var session = new PresenceSessionState("1:x", true, DateTimeOffset.UnixEpoch, "XBSX", new Dictionary<string, object>(), "XBL", "x9qz");

            var presence = PresenceTracker.Describe("1", [session], DateTimeOffset.UnixEpoch, names);

            Assert.True(names.Knows("x9qz"));
            Assert.Equal("Need for Speed Unbound", presence.GameName);
            Assert.Equal("Need for Speed Unbound on XBSX", presence.Game);
        }
        finally { File.Delete(path); }
    }
}

public class SnowPlayTests
{
    [Fact]
    public void Write_CarriesSnowsBlockNextToTheOfferId()
    {
        var json = SnowPlayData.Write("OFB-EAST:109552154", new SnowPlay("bf4", "6bf4e283-2ba7", "Core #1", "783086198"));
        Assert.Contains("\"gameProductId\":\"OFB-EAST:109552154\"", json);
        Assert.Equal(new SnowPlay("bf4", "6bf4e283-2ba7", "Core #1", "783086198"), SnowPlayData.Read(json));
    }

    [Fact]
    public void Read_IgnoresPresenceFromOtherClients()
    {
        Assert.Null(SnowPlayData.Read("{\"gameProductId\":\"Origin.OFR.50.0001\",\"version\":1}"));
        Assert.Null(SnowPlayData.Read("not json"));
        Assert.Null(SnowPlayData.Read(null));
    }

    [Fact]
    public void Write_IsEmptyWithNothingToSay() => Assert.Null(SnowPlayData.Write(null, null));
}
