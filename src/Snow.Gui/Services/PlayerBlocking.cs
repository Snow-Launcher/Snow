using Snow.App;
using Snow.Content.Social;

namespace Snow.Gui.Services;

public sealed class PlayerBlocking(FriendsHub hub, AppUi ui, GuiReporter reporter)
{
    public event Action? Changed;

    public async Task<bool> BlockAsync(string name, EaPlayer? player = null)
    {
        if (await ui.AskAsync($"Block {name}?",
                "EA blocks them for this account: they can't send you friend requests, and you won't see each other's status. You can unblock them in your friends.",
                new DialogChoice("Cancel"), new DialogChoice("Block", Danger: true)) != "Block") return false;
        try
        {
            var result = await Task.Run(() => player is not null ? hub.BlockAsync(player) : hub.BlockAsync(name));
            if (result.Ok) reporter.Info(result.Message); else reporter.Warn(result.Message);
            if (result.Ok) Changed?.Invoke();
            return result.Ok;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidOperationException or NotSignedInException)
        {
            reporter.Warn($"Couldn't block {name}: {ex.Message}");
            return false;
        }
    }
}
