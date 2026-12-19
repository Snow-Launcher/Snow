using Snow.Core.Battlelog;

namespace Snow.Core.Tests;

public class BattleReportsTests
{
    [Fact]
    public void Bf4_lists_give_the_result_from_your_team()
    {
        const string json = """
            {"type":"success","data":{"gameReports":[
              {"gameReportId":"2127","createdAt":1795980281,"name":"!   #1 [TNE]   The Next Era","map":"MP_Siege","gameMode":"64","winner":1,"playerTeam":1,"player":{"personaId":"783086198"}},
              {"gameReportId":"2128","createdAt":1795980000,"name":"Core #1","map":"MP_Prison","gameMode":"64","winner":2,"playerTeam":1,"player":{"personaId":"783086198"}},
              {"gameReportId":"2129","createdAt":1795970000,"name":"Rush","map":"MP_Resort","gameMode":"2","winner":0,"playerTeam":2,"player":{"personaId":"783086198"}}]}}
            """;

        var reports = BattleReports.ParseWarsawList("bf4", json);

        Assert.Equal([BattleResult.Won, BattleResult.Lost, BattleResult.Unknown], reports.Select(r => r.Result));
        Assert.Equal("! #1 [TNE] The Next Era", reports[0].Server);
        Assert.Equal("783086198", reports[0].PersonaId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1795980281), reports[0].PlayedAt);
    }

    [Fact]
    public void Bf3_previews_read_their_win_status()
    {
        const string json = """
            {"type":"success","data":[
              {"reportId":"94651955","createdAt":1795976758,"personaId":"783086198","serverName":"[TNT]#1 GULF OF OMAN","mapName":"XP1_002","gameMode":"64","winStatus":3},
              {"reportId":"94649120","createdAt":1795976000,"personaId":"783086198","serverName":"PL | CANALS","mapName":"MP_017","gameMode":"32","winStatus":2}]}
            """;

        var reports = BattleReports.ParseBf3Previews(json);

        Assert.Equal([BattleResult.LeftEarly, BattleResult.Lost], reports.Select(r => r.Result));
        Assert.Equal("XP1_002", reports[0].Map);
    }

    [Fact]
    public void A_full_bf3_report_finds_you_in_your_team()
    {
        const string json = """
            {"gameReport":{"winner":2,"players":{
              "1":[{"personaId":"804678876","team":1,"kills":30,"deaths":23,"combatScore":9000,"rank":145,"dnf":false}],
              "2":[{"personaId":"783086198","team":2,"kills":12,"deaths":4,"combatScore":4100,"rank":145,"dnf":false}]}}}
            """;

        var stats = BattleReports.ParseDetails(json, "783086198").Me;

        Assert.Equal(new BattleReportStats(12, 4, 4100, 145, BattleResult.Won, 2), stats);
    }

    [Theory]
    [InlineData(2, BattleResult.Won)]
    [InlineData(1, BattleResult.Lost)]
    public void A_bf4_report_names_the_winner_on_the_team(int myTeam, BattleResult expected)
    {
        var json = """
            {"players":{"783086198":{"personaId":"783086198","team":MINE,"kills":3,"deaths":5,"combatScore":900,"rank":21,"dnf":false},
                        "1":{"personaId":"1","team":1}},
             "teams":{"1":{"id":1,"isWinner":false},"2":{"id":2,"isWinner":true}}}
            """.Replace("MINE", myTeam.ToString(System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expected, BattleReports.ParseDetails(json, "783086198").Me!.Result);
    }

    [Fact]
    public void A_full_bf4_report_without_you_has_no_stats()
    {
        const string json = """{"players":{"1004688215019":{"personaId":"1004688215019","team":2,"dnf":true}},"teams":{}}""";

        Assert.Null(BattleReports.ParseDetails(json, "783086198").Me);
    }

    [Fact]
    public void An_old_report_battlelog_no_longer_keeps_is_expired()
    {
        const string json = """{"isOwnBattleReport":false,"gameReport":null,"isBrokenBattleReport":true,"isBRPremiumFeaturesEnabled":true}""";

        var details = BattleReports.ParseDetails(json, "783086198");

        Assert.True(details.Expired);
        Assert.Null(details.Me);
        Assert.Empty(details.Teams);
    }

    [Fact]
    public void A_bf3_scoreboard_has_both_factions_by_score_without_spectators()
    {
        const string json = """
            {"isBrokenBattleReport":false,"gameReport":{"winner":2,"teamFactionMapping":{"1":"US","2":"RU"},"players":{
              "0":[{"personaId":"9","team":0,"persona":{"personaName":"Spectator","clanTag":""}}],
              "1":[{"personaId":"1","team":1,"kills":3,"deaths":9,"combatScore":800,"squadId":1,"dnf":false,"persona":{"personaName":"Low","clanTag":""}},
                   {"personaId":"2","team":1,"kills":20,"deaths":4,"combatScore":4200,"squadId":2,"dnf":true,"persona":{"personaName":"High","clanTag":"TAG"}}],
              "2":[{"personaId":"783086198","team":2,"kills":12,"deaths":4,"combatScore":4100,"rank":145,"squadId":1,"dnf":false,"persona":{"personaName":"Bree_ArnoId","clanTag":""}}]}}}
            """;

        var details = BattleReports.ParseDetails(json, "783086198");

        Assert.False(details.Expired);
        Assert.Equal(["US", "RU"], details.Teams.Select(t => t.Name));
        Assert.Equal([false, true], details.Teams.Select(t => t.Won));
        Assert.Equal(new ScoreboardPlayer("2", "High", "TAG", 20, 4, 4200, 2, true), details.Teams[0].Players[0]);
        Assert.Equal(145, details.Teams[1].Players[0].Rank);
        Assert.Equal("Low", details.Teams[0].Players[1].Name);
        Assert.Equal(BattleResult.Won, details.Me!.Result);
    }

    [Fact]
    public void A_bf4_scoreboard_takes_team_names_and_the_winner_from_its_teams()
    {
        const string json = """
            {"teams":{"1":{"id":1,"name":"US","isWinner":false},"2":{"id":2,"name":"CN","isWinner":true}},
             "players":{"783086198":{"personaId":"783086198","team":1,"kills":0,"deaths":0,"combatScore":0,"rank":21,"dnf":true,"persona":{"personaName":"Bree_ArnoId","clanTag":""}},
                        "985309940":{"personaId":"985309940","team":2,"kills":40,"deaths":10,"combatScore":9000,"dnf":false,"persona":{"personaName":"Ace","clanTag":"XG"}}}}
            """;

        var details = BattleReports.ParseDetails(json, "783086198");

        Assert.Equal(["US", "CN"], details.Teams.Select(t => t.Name));
        Assert.True(details.Teams[1].Won);
        Assert.Equal("Ace", details.Teams[1].Players.Single().Name);
        Assert.Equal(BattleResult.LeftEarly, details.Me!.Result);
    }

    [Fact]
    public void A_web_page_instead_of_data_is_recognised_by_its_title()
    {
        var page = "\n\n\n\n\n\n\n\n<!DOCTYPE html>\n<html><head><title>Battlelog - Something went wrong</title></head></html>";
        Assert.Equal("\"Battlelog - Something went wrong\"", BattleReports.WebPageTitle(page));
        Assert.Equal("no title", BattleReports.WebPageTitle("<html></html>"));
        Assert.Null(BattleReports.WebPageTitle("{\"type\":\"success\"}"));
    }
}
