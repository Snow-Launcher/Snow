namespace Snow.Core.Game;

public static partial class MapNames
{
    private static readonly Dictionary<string, string> Bf3 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MP_001"] = "Grand Bazaar", ["MP_003"] = "Tehran Highway", ["MP_007"] = "Caspian Border", ["MP_011"] = "Seine Crossing",
        ["MP_012"] = "Operation Firestorm", ["MP_013"] = "Damavand Peak", ["MP_017"] = "Noshahr Canals", ["MP_018"] = "Kharg Island",
        ["MP_Subway"] = "Operation Métro",
        ["XP1_001"] = "Strike at Karkand", ["XP1_002"] = "Gulf of Oman", ["XP1_003"] = "Sharqi Peninsula", ["XP1_004"] = "Wake Island",
        ["XP2_Factory"] = "Scrapmetal", ["XP2_Office"] = "Operation 925", ["XP2_Palace"] = "Donya Fortress", ["XP2_Skybar"] = "Ziba Tower",
        ["XP3_Alborz"] = "Alborz Mountains", ["XP3_Desert"] = "Bandar Desert", ["XP3_Shield"] = "Armored Shield", ["XP3_Valley"] = "Death Valley",
        ["XP4_FD"] = "Markaz Monolith", ["XP4_Parl"] = "Azadi Palace", ["XP4_Quake"] = "Epicenter", ["XP4_Rubble"] = "Talah Market",
        ["XP5_001"] = "Operation Riverside", ["XP5_002"] = "Nebandan Flats", ["XP5_003"] = "Kiasar Railroad", ["XP5_004"] = "Sabalan Pipeline",
    };

    private static readonly Dictionary<string, string> Bf4 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MP_Abandoned"] = "Zavod 311", ["MP_Damage"] = "Lancang Dam", ["MP_Flooded"] = "Flood Zone", ["MP_Journey"] = "Golmud Railway",
        ["MP_Naval"] = "Paracel Storm", ["MP_Prison"] = "Operation Locker", ["MP_Resort"] = "Hainan Resort", ["MP_Siege"] = "Siege of Shanghai",
        ["MP_TheDish"] = "Rogue Transmission", ["MP_Tremors"] = "Dawnbreaker",
        ["XP0_Caspian"] = "Caspian Border 2014", ["XP0_Firestorm"] = "Operation Firestorm 2014", ["XP0_Metro"] = "Operation Metro 2014", ["XP0_Oman"] = "Gulf of Oman 2014",
        ["XP1_001"] = "Silk Road", ["XP1_002"] = "Altai Range", ["XP1_003"] = "Guilin Peaks", ["XP1_004"] = "Dragon Pass",
        ["XP2_001"] = "Lost Islands", ["XP2_002"] = "Nansha Strike", ["XP2_003"] = "Wave Breaker", ["XP2_004"] = "Operation Mortar",
        ["XP3_MarketPl"] = "Pearl Market", ["XP3_Prpganda"] = "Propaganda", ["XP3_UrbanGdn"] = "Lumphini Garden", ["XP3_WtrFront"] = "Sunken Dragon",
        ["XP4_Arctic"] = "Operation Whiteout", ["XP4_SubBase"] = "Hammerhead", ["XP4_Titan"] = "Hangar 21", ["XP4_WlkrFtry"] = "Giants of Karelia",
        ["XP5_Night_01"] = "Zavod: Graveyard Shift", ["XP6_CMP"] = "Operation Outbreak", ["XP7_Valley"] = "Dragon Valley 2015",
    };

    private static readonly Dictionary<string, string> Bfh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MP_Bank"] = "Bank Job", ["MP_Bloodout"] = "The Block", ["MP_Desert05"] = "Dust Bowl", ["MP_Downtown"] = "Downtown",
        ["MP_Eastside"] = "Derailed", ["MP_Glades"] = "Everglades", ["MP_Growhouse"] = "Growhouse", ["MP_Hills"] = "Hollywood Heights",
        ["MP_OffShore"] = "Riptide",
        ["XP1_MallCops"] = "Black Friday", ["XP1_Nights"] = "Code Blue", ["XP1_Projects"] = "The Beat", ["XP1_Sawmill"] = "Backwoods",
        ["XP25_Bank"] = "Night Job", ["XP25_Sawmill"] = "Night Woods",
        ["XP2_Cargoship"] = "The Docks", ["XP2_Coastal"] = "Break Pointe", ["XP2_Museum02"] = "Museum", ["XP2_Precinct7"] = "Precinct 7",
        ["XP3_Border"] = "Double Cross", ["XP3_Cistern02"] = "Diversion", ["XP3_Highway"] = "Pacific Highway", ["XP3_TrainDodge"] = "Train Dodge",
        ["XP4_Alcatraz"] = "Alcatraz", ["XP4_Cemetery"] = "Cemetery", ["XP4_ChinaTown"] = "Chinatown", ["XP4_SnowCrash"] = "Thin Ice",
    };

    private static readonly Dictionary<string, string[]> PackNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bf3"] = ["", "Back to Karkand", "Close Quarters", "Armored Kill", "Aftermath", "End Game"],
        ["bf4"] = ["Second Assault", "China Rising", "Naval Strike", "Dragon's Teeth", "Final Stand", "Night Operations", "Community Operations", "Legacy Operations"],
        ["bfh"] = ["", "Criminal Activity", "Robbery", "Getaway", "Betrayal"],
    };

    public static string? Of(string game, string? map) =>
        map is null ? null : NamesOf(game)?.GetValueOrDefault(map);

    public static IReadOnlyList<(string Code, string Name)> Known(string game) =>
        NamesOf(game)?.Select(m => (m.Key, m.Value)).ToList() ?? new List<(string, string)>();

    public static int? PackOf(string? map) =>
        map is not null && PackPrefix().Match(map) is { Success: true } m && int.TryParse(m.Groups[1].Value, out var pack) ? pack : null;

    public static string PackName(string game, int pack) =>
        PackNames.TryGetValue(game == "vu" ? "bf3" : game, out var names) && pack < names.Length && names[pack].Length > 0 ? names[pack] : $"DLC pack {pack}";

    private static Dictionary<string, string>? NamesOf(string game) => game switch
    {
        "bf3" or "vu" => Bf3,
        "bf4" => Bf4,
        "bfh" => Bfh,
        _ => null,
    };

    [System.Text.RegularExpressions.GeneratedRegex(@"^XP(\d+)_", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex PackPrefix();
}
