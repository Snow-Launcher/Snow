using System.Text;
using System.Text.Json;

namespace Snow.Core.Battlelog;

public static class BattlelogVisibility
{
    public static async Task<ProfileForm> ReadAsync(BattlelogSession session, string section, CancellationToken cancellationToken)
    {
        var html = await session.Http.GetStringAsync($"{BattlelogSession.Host}/{section}/profile/edit/", cancellationToken).ConfigureAwait(false);
        return ProfileForm.Parse(html) ?? throw new InvalidOperationException("Battlelog's profile page has no settings form.");
    }

    public static async Task<bool> IsIdleAsync(BattlelogSession session, string section, CancellationToken cancellationToken) =>
        Message(await session.GetXhrAsync($"/{section}/comcenter/checkIdle/", cancellationToken).ConfigureAwait(false)) is "IDLE";

    public static async Task<bool> MarkActiveAsync(BattlelogSession session, string section, CancellationToken cancellationToken)
    {
        if (!await IsIdleAsync(session, section, cancellationToken).ConfigureAwait(false)) return false;
        var answer = await session.GetXhrAsync($"/{section}/comcenter/setActive/", cancellationToken).ConfigureAwait(false);
        if (Message(answer) != "OK") throw new InvalidOperationException($"Battlelog didn't mark you active ({Message(answer) ?? "signed out"}).");
        return true;
    }

    public static async Task SignOutAsync(BattlelogSession session, string section, CancellationToken cancellationToken)
    {
        using var response = await session.Http.GetAsync($"{BattlelogSession.Host}/{section}/session/logout/", cancellationToken).ConfigureAwait(false);
    }

    public static async Task TurnVisibleAsync(BattlelogSession session, string section, CancellationToken cancellationToken)
    {
        var answer = await session.GetXhrAsync($"/{section}/profile/turnVisible/", cancellationToken).ConfigureAwait(false);
        if (Message(answer) != "OK") throw new InvalidOperationException($"Battlelog didn't turn presence on ({Message(answer) ?? "no answer"}).");
    }

    public static async Task<IReadOnlyList<string>> TurnInvisibleAsync(BattlelogSession session, string section, ProfileForm before, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, BattlelogSession.Host + before.Action)
        {
            Content = new StringContent(before.Body(visible: false, session.PostChecksum), Encoding.UTF8, "application/x-www-form-urlencoded"),
        };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        using var response = await session.Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var answer = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || Message(answer) is "COMMUNITYBANNED" or "GRAVATARDISABLED")
            throw new InvalidOperationException($"Battlelog didn't save the profile (HTTP {(int)response.StatusCode}{(Message(answer) is { } m ? ", " + m : "")}).");

        var after = await ReadAsync(session, section, cancellationToken).ConfigureAwait(false);
        if (after.Visible) throw new InvalidOperationException("Battlelog kept presence on.");
        return before.Differences(after).ToList();
    }

    private static string? Message(string json)
    {
        try
        {
            var start = json.IndexOf('{');
            if (start < 0) return null;
            using var doc = JsonDocument.Parse(json.AsMemory(start));
            return doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}
