using Snow.Core.Battlelog;

namespace Snow.Core.Tests;

public class PlayerRoundStatsTests
{
    private const string Bf3General = """
        {"gameReport":{"winner":2,"players":{
          "1":[{"personaId":"239438697","team":1,"kills":63,"deaths":21,"combatScore":9901,"killAssists":4,"accuracy":0.2635,"killStreak":0,"heals":0,"revives":null,"dnf":false}],
          "2":[{"personaId":"1008268354892","team":2,"kills":58,"deaths":14,"combatScore":13248,"killAssists":2,"accuracy":0.2083,"killStreak":0,"heals":0,"revives":null,"dnf":false}]}}}
        """;

    private const string Bf3Player = """
        {"topWeapon":{"name":"A7278B05-8D76-4A40-B65D-4414490F6886","kills":26,"nameSID":"BF3_ID_P_WNAME_M16A4","image":"m16a4","slug":"m16a3"},
         "unlocks":{"awards":[{"unlockId":"r11","group":"AwardGroup_Ribbons","timesTaken":6,"nameSID":"BF3_ID_P_AWARD_R11_NAME"},
                              {"unlockId":"r20","group":"AwardGroup_Ribbons","timesTaken":3,"nameSID":"BF3_ID_P_AWARD_R20_NAME"}]},
         "playerReport":{"intData":{"r11_00":"6","r11_00_a":"412","c___k_g":"58","c___k_g_a":"31337","c___d_g":"14","c___ka_g":"2",
                                    "c___sfw_g":"1080","c___shw_g":"225","score":"14448","c_arM16__kwa_g":"26"},"floatData":{"elo":-150.15}}}
        """;

    [Fact]
    public void A_bf3_round_estimates_headshots_from_accuracy_ribbons()
    {
        var round = BattleReports.ParseRound("bf3", Bf3General, Bf3Player, "1008268354892")!;

        Assert.True(round.HasPlayerReport);
        Assert.Equal(58, round.Kills);
        Assert.Equal(14, round.Deaths);
        Assert.Equal(1080, round.ShotsFired);
        Assert.Equal(225, round.ShotsHit);
        Assert.Equal(0.2083, round.Accuracy!.Value, 4);
        Assert.Equal(6, round.HeadshotRibbons);
        Assert.Equal(5, round.HeadshotsPerRibbon);
        Assert.Equal(30, round.HeadshotsAtLeast);
        Assert.Equal(30 / 58.0, round.HeadshotsPerKillAtLeast!.Value, 6);
        Assert.Equal("52%", round.HeadshotsPerKillAtLeast.Value.ToString("0%", CultureInfo.InvariantCulture));
        Assert.Equal(new TopWeapon("M16A3", 26), round.TopWeapon);
        Assert.Equal(BattleResult.Won, round.Result);
    }

    [Fact]
    public void Values_a_game_does_not_record_stay_unknown()
    {
        var round = BattleReports.ParseRound("bf3", Bf3General, null, "1008268354892")!;

        Assert.False(round.HasPlayerReport);
        Assert.Equal(58, round.Kills);
        Assert.Equal(2, round.KillAssists);
        Assert.Equal(0.2083, round.Accuracy!.Value, 4);
        Assert.Null(round.ShotsFired);
        Assert.Null(round.HeadshotRibbons);
        Assert.Null(round.HeadshotsAtLeast);
        Assert.Null(round.HeadshotsPerKillAtLeast);
        Assert.Null(round.BestStreak);
        Assert.Null(round.Heals);
        Assert.Null(round.Revives);
        Assert.Null(round.VehiclesDestroyed);
        Assert.Null(round.TopWeapon);
    }

    [Fact]
    public void A_bf4_round_reads_its_own_report_inside_the_general_report()
    {
        const string json = """
            {"winner":1,"players":{"783086198":{"personaId":"783086198","team":1,"kills":12,"deaths":6,"combatScore":3100,"killAssists":3,
                                               "accuracy":0.19,"killStreak":5,"heals":40,"revives":2,"skill":250,"dnf":false}},
             "playerReport":{"personaId":"783086198","stats":{"kills":12,"deaths":6,"shots_hit":50.0,"shots_fired":200.0,"vehicle_destroyed":1,"assists":3,"accuracy":25},
                             "unlocks":{"awards":[{"unlockId":"R04","timesTaken":2},{"unlockId":"r040","timesTaken":9}]},"best":{"weapon":null,"vehicle":null}}}
            """;

        Assert.True(BattleReports.EmbedsPlayerReport(json));
        var round = BattleReports.ParseRound("bf4", json, null, "783086198")!;

        Assert.Equal(0.25, round.Accuracy);
        Assert.Equal(5, round.BestStreak);
        Assert.Equal(40, round.Heals);
        Assert.Equal(2, round.Revives);
        Assert.Equal(1, round.VehiclesDestroyed);
        Assert.Equal(2, round.HeadshotRibbons);
        Assert.Equal(6, round.HeadshotsAtLeast);
        Assert.Null(round.TopWeapon);
    }

    [Fact]
    public void Broken_player_reports_are_not_player_reports()
    {
        Assert.False(BattleReports.IsPlayerReport("""{"isBrokenBattleReport":true}"""));
        Assert.False(BattleReports.IsPlayerReport("<html></html>"));
        Assert.True(BattleReports.IsPlayerReport(Bf3Player));
        Assert.False(BattleReports.EmbedsPlayerReport(Bf3General));
        Assert.Equal("/bf3/battlereport/loadplayerreport/94596410/1/1008268354892/", BattleReports.PlayerReportPath("bf3", "94596410", "1008268354892"));
    }

    [Fact]
    public void A_round_you_are_not_in_has_no_stats()
    {
        Assert.Null(BattleReports.ParseRound("bf3", Bf3General, Bf3Player, "1"));
    }

    [Fact]
    public void Averages_count_only_rounds_with_stats()
    {
        var bf3 = BattleReports.ParseRound("bf3", Bf3General, Bf3Player, "1008268354892");
        var plain = new PlayerRoundStats("bf4", BattleResult.Lost, 10, 10, 2000) { Accuracy = 0.1 };

        var averages = RoundAverages.Of([bf3, null, plain]);

        Assert.Equal(3, averages.Games);
        Assert.Equal(2, averages.Counted);
        Assert.Equal(0.5, averages.WinRate);
        Assert.Equal(34, averages.KillsPerGame);
        Assert.Equal(68 / 24.0, averages.KillDeathRatio!.Value, 6);
        Assert.Equal(225 / 1080.0, averages.Accuracy!.Value, 6);
        Assert.Equal(30 / 58.0, averages.HeadshotsPerKillAtLeast!.Value, 6);
        Assert.Equal(0, averages.BestIndex);
    }
}
