namespace Snow.LocalServer.Battlelog;

public sealed record BattlelogGame(string Tag, string PipeName);

public static class BattlelogGames
{
    private static readonly Dictionary<int, BattlelogGame> ByMasterTitle = new Dictionary<int, BattlelogGame>
    {
        [50182]  = new("VENICE", "venice_snowroller"),
        [76889]  = new("WARSAW", "warsaw_snowroller"),
        [182288] = new("OMAHA-MAINLINE", "omaha_snowroller"),
    };

    public static BattlelogGame? ByMasterTitleId(int masterTitleId) =>
        ByMasterTitle.TryGetValue(masterTitleId, out var g) ? g : null;
}
