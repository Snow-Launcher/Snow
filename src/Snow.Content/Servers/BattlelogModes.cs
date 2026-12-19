namespace Snow.Content.Servers;

public static class BattlelogModes
{
    private static readonly Dictionary<long, string> ModeLabels = new()
    {
        [1] = "Conquest Small", [2] = "Rush", [4] = "Squad Rush", [8] = "Squad Deathmatch", [16] = "Onslaught", [32] = "Team Deathmatch",
        [64] = "Conquest Large", [128] = "Conquest Assault Large", [256] = "Conquest Assault", [512] = "Gun Master", [1024] = "Conquest Domination",
        [2048] = "TDM Close Quarters", [8192] = "Combat Mission", [131072] = "Tank Superiority", [262144] = "Objective Raid",
        [524288] = "Capture the Flag", [1048576] = "Bomb Squad", [2097152] = "Obliteration", [4194304] = "Scavenger", [8388608] = "Air Superiority",
        [33554432] = "Carrier Assault", [67108864] = "Carrier Assault Large", [134217728] = "Carrier Assault Small",
        [268435456] = "Blood Money", [536870912] = "Conquest Small", [1073741824] = "Conquest Large", [2147483648] = "Heist",
        [4294967296] = "Hotwire", [8589934592] = "Crosshair", [17179869184] = "Rescue", [34359738368] = "Chain Link",
        [137438953472] = "Squad Obliteration", [274877906944] = "Bounty Hunter", [549755813888] = "Squad Heist",
    };

    public static string? ModeLabel(string? code) =>
        long.TryParse(code, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var bits)
            ? ModeLabels.GetValueOrDefault(bits) : null;

    public static string? Bf4ModeName(string? code) => code switch
    {
        "1" => "ConquestSmall",
        "2" => "RushLarge",
        "8" => "SquadDeathMatch",
        "32" => "TeamDeathMatch",
        "64" => "ConquestLarge",
        "512" => "GunMaster",
        "1024" => "Domination",
        "524288" => "CaptureTheFlag",
        "2097152" => "Obliteration",
        "8388608" => "AirSuperiority",
        "16777216" => "Elimination",
        "67108864" => "CarrierAssaultLarge",
        "134217728" => "CarrierAssaultSmall",
        "34359738368" => "Chainlink",
        "137438953472" => "SquadObliteration",
        _ => null,
    };
}
