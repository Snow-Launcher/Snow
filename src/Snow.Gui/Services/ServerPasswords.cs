using Snow.Core.Battlelog;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Services;

public sealed class ServerPasswords(ServerListCache servers, AppUi ui, ServerPasswordStore saved)
{
    public async Task<(bool Go, string? Password)> AskAsync(string game, string serverGuid, string? serverName = null, bool? hasPassword = null)
    {
        if (hasPassword is null)
        {
            var listed = servers.TryFind(game, serverGuid) ?? await servers.FindAsync(game, serverGuid, TimeSpan.FromMinutes(5));
            hasPassword = listed?.Password == true;
            serverName ??= listed?.DisplayName;
        }
        if (hasPassword != true) return (true, null);

        var known = saved.Find(game, serverGuid);
        var typed = await ui.AskTextAsync("This server has a password",
            serverName is { Length: > 0 } ? $"{serverName} asks for a password to join." : "It asks for a password to join.",
            new DialogInput("Password", known ?? "", Secret: true), "Join");
        if (typed is null) return (false, null);
        saved.Remember(game, serverGuid, typed);
        return (true, typed);
    }

    public void Remember(string game, string serverGuid, string password) => saved.Remember(game, serverGuid, password);
}
