namespace Snow.Gui.Services;

public sealed class AppNavigation
{
    public event Action<string, string>? ServerRequested;

    public event Action<string?, Snow.App.AccountBattleReport?>? ReportsRequested;

    public void ShowReports(string? game, Snow.App.AccountBattleReport? report = null) => ReportsRequested?.Invoke(game, report);

    public event Action<Snow.Gui.ViewModels.Page>? PageRequested;

    public void ShowPage(Snow.Gui.ViewModels.Page page) => PageRequested?.Invoke(page);

    public event Action<string?, string>? PlayerRequested;

    public void ShowPlayer(string? pd, string name)
    {
        if (name.Length > 0 || pd is { Length: > 0 }) PlayerRequested?.Invoke(pd, name);
    }

    public void ShowServer(string game, string guid)
    {
        if (game.Length > 0 && guid.Length > 0) ServerRequested?.Invoke(game, guid);
    }
}
