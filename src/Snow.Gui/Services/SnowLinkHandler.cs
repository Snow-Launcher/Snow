using Snow.App;
using Snow.Core.Battlelog;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Services;

public sealed class SnowLinkHandler(AppHost host, GameResolver resolver, MapDlcCheck mapCheck, ServerPasswords passwords,
    ServerListCache servers, JoinStatusViewModel join, GuiReporter reporter)
{
    public async Task OpenAsync(string link)
    {
        if (Snow.Core.Platform.DiscordLaunchScheme.IsLink(link))
        {
            await OpenFromDiscordAsync(link);
            return;
        }
        SnowLink parsed;
        try { parsed = SnowLink.Parse(link); }
        catch (InvalidOperationException ex)
        {
            reporter.Warn($"Snow can't open this link: {ex.Message}");
            return;
        }
        if (parsed.Action == SnowAction.Launch) await LaunchAsync(parsed.GameAlias);
        else if (parsed.ServerGuid is { } guid) await JoinAsync(parsed, guid);
        else reporter.Warn("This join link names no server.");
    }

    private async Task OpenFromDiscordAsync(string link)
    {
        if (await DiscordJoins.GameForLinkAsync(link) is not { } game)
        {
            reporter.Warn("Discord asked Snow to start a game Snow doesn't join from Discord.");
            return;
        }
        join.Waiting("Starting from Discord", "Checking Discord for a server");
        var joined = await DiscordJoins.WaitForJoinAsync(game);
        join.StopWaiting();
        if (joined is { ServerGuid: { } guid }) await JoinAsync(joined, guid);
        else await LaunchAsync(game);
    }

    private async Task LaunchAsync(string game)
    {
        if (game == "vu") { await host.LaunchVuAsync(); return; }
        if (await resolver.ResolveAsync(game, reporter) is not { } profile)
        {
            reporter.Warn($"Snow couldn't find {game} in your library.");
            return;
        }
        await host.LaunchAsync(profile, null);
    }

    private async Task JoinAsync(SnowLink link, string guid)
    {
        var game = link.GameAlias;
        if (game != "vu" && !GameResolver.HasBattlelogJoin(game))
        {
            reporter.Warn($"Snow can't join {game} servers from a link; start the game instead.");
            return;
        }
        var listed = await servers.FindAsync(game, guid, TimeSpan.FromMinutes(1));
        var name = listed?.DisplayName ?? "the server";
        if (!await mapCheck.ConfirmAsync(game, guid, listed?.Map, listed?.MapLabel)) return;
        var password = link.Password;
        if (password is not null) passwords.Remember(game, guid, password);
        else
        {
            var (go, asked) = await passwords.AskAsync(game, guid, name, listed?.Password);
            if (!go) return;
            password = asked;
        }
        var spectate = link.Role.Equals("spectator", StringComparison.OrdinalIgnoreCase);
        var title = link.SquadPersonaId is not null ? "Joining your friend's squad" : spectate ? "Getting ready to spectate" : "Getting ready to join";
        await join.RunAsync(title, name, async (say, ct) =>
        {
            var profile = game == "vu" ? null : await resolver.ResolveAsync(game, null, ct);
            return await host.JoinAsync(profile, game, guid, link.SquadPersonaId, spectate, say, password, ct);
        }, window: game != "vu");
    }
}
