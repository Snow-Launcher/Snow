using System.Text.Json;
using System.Text.RegularExpressions;
using Snow.Content.Servers;

namespace Snow.App;

public sealed partial class ServerBrowser
{
    internal static ulong? ReadGameId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("context", out var context) || !context.TryGetProperty("server", out var server) ||
                !server.TryGetProperty("gameId", out var id)) return null;
            return id.ValueKind switch
            {
                JsonValueKind.Number when id.TryGetUInt64(out var n) => n,
                JsonValueKind.String when ulong.TryParse(id.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) => n,
                _ => null,
            };
        }
        catch (JsonException) { return null; }
    }

    internal static (IReadOnlyList<ServerPlayer> Players, IReadOnlyList<int?> Tickets, int MaxPlayers) ReadLive(System.Text.Json.Nodes.JsonObject live)
    {
        var players = new List<ServerPlayer>();
        if (live["teamInfo"] is System.Text.Json.Nodes.JsonObject teams)
            foreach (var (teamKey, team) in teams)
            {
                if (!int.TryParse(teamKey, NumberStyles.None, CultureInfo.InvariantCulture, out var teamId) || team?["players"] is not System.Text.Json.Nodes.JsonObject members) continue;
                foreach (var (personaId, p) in members)
                {
                    if (p is null || (string?)p["name"] is not { Length: > 0 } name) continue;
                    players.Add(new ServerPlayer(name, teamId, SquadNames.Of((int?)p["squad"] ?? 0), (int)Math.Min(int.MaxValue, (long?)p["score"] ?? 0),
                        (int?)p["kills"] ?? 0, (int?)p["deaths"] ?? 0, null, (int?)p["rank"] ?? 0)
                    {
                        PersonaId = personaId,
                        ClanTag = (string?)p["tag"] is { Length: > 0 } tag ? tag : null,
                    });
                }
            }
        var score = live["conquest"] ?? live["deathmatch"];
        var tickets = new List<int?>();
        if (score is System.Text.Json.Nodes.JsonObject byTeam)
            for (var team = 1; byTeam[team.ToString(CultureInfo.InvariantCulture)] is { } t; team++)
                tickets.Add((int?)t["tickets"] ?? (int?)t["kills"]);
        else if (live["rush"]?["attackers"] is { } attackers && (int?)attackers["team"] is { } attackerTeam and > 0)
            for (var team = 1; team <= Math.Max(2, attackerTeam); team++)
                tickets.Add(team == attackerTeam ? (int?)attackers["tickets"] : null);
        return (players, tickets, (int?)live["maxPlayers"] ?? 0);
    }

    internal static (int Current, int Next) ReadRotationPosition(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("context", out var context) || !context.TryGetProperty("server", out var server) ||
                !server.TryGetProperty("maps", out var maps) || maps.ValueKind != JsonValueKind.Object) return (-1, -1);
            var current = maps.TryGetProperty("currentMapIndex", out var c) && TryNumber(c, out var cn) ? cn : -1;
            var next = maps.TryGetProperty("nextMapIndex", out var n) && TryNumber(n, out var nn) ? nn : -1;
            return (current, next);
        }
        catch (JsonException) { return (-1, -1); }
    }

    private static readonly (string Code, string Label, char Kind)[] SettingCodes =
    [
        ("vgmc", "Tickets", '%'), ("vvsa", "Vehicles", 's'), ("vvsd", "Vehicle spawn delay", '%'), ("vbdm", "Bullet damage", '%'),
        ("vshe", "Soldier health", '%'), ("vprt", "Respawn time", '%'), ("vrhe", "Health regeneration", 's'), ("vffi", "Friendly fire", 's'),
        ("vkca", "Kill cam", 's'), ("vmin", "Minimap", 's'), ("vmsp", "Minimap spotting", 's'), ("v3sp", "3D spotting", 's'),
        ("vhud", "HUD", 's'), ("v3ca", "3rd-person vehicle camera", 's'), ("vnta", "Enemy name tags", 's'), ("vaba", "Team balance", 's'),
        ("vcmd", "Commander", 's'), ("vtkk", "Kick after team kills", 'n'), ("vnit", "Idle kick", 't'),
    ];

    internal static string? PresetName(int preset) => preset switch
    {
        1 => "Normal", 2 => "Hardcore", 4 => "Infantry only", 8 => "Custom", 16 => "Classic", _ => null,
    };

    internal static string? PresetName(string? preset) => preset?.ToUpperInvariant() switch
    {
        "NORMAL" => "Normal", "HARDCORE" or "HCNOMAP" => "Hardcore", "INFANTRY" => "Infantry only", "CUSTOM" => "Custom", "CLASSIC" => "Classic", _ => null,
    };

    internal static ServerRules? ReadRules(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("context", out var context) || !context.TryGetProperty("server", out var server) ||
                server.ValueKind != JsonValueKind.Object) return null;
            var settings = new List<ServerRule>();
            if (server.TryGetProperty("settings", out var s) && s.ValueKind == JsonValueKind.Object)
                foreach (var (code, label, kind) in SettingCodes)
                {
                    if (!s.TryGetProperty(code, out var v) || !TryNumber(v, out var n)) continue;
                    settings.Add(new ServerRule(label, kind switch
                    {
                        '%' => $"{n} %",
                        's' => n != 0 ? "On" : "Off",
                        'n' => n > 0 ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "Off",
                        _ => n > 0 ? Duration(n) : "Off",
                    }));
                }
            var preset = server.TryGetProperty("preset", out var p) && TryNumber(p, out var pn) ? PresetName(pn) : null;
            int? tickRate = server.TryGetProperty("tickRate", out var t) && TryNumber(t, out var tn) && tn > 0 ? tn : null;
            var fairFight = server.TryGetProperty("fairfight", out var f) && TryNumber(f, out var fn) && fn == 1;
            return new ServerRules(preset, tickRate, fairFight, settings);
        }
        catch (JsonException) { return null; }
    }

    internal static string Duration(int seconds) => seconds switch
    {
        < 60 => $"{seconds} s",
        < 3600 => seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds / 60} min {seconds % 60} s",
        _ => (seconds % 3600 / 60) is var minutes and > 0 ? $"{seconds / 3600} h {minutes} min" : $"{seconds / 3600} h",
    };

    private static bool TryNumber(JsonElement value, out int number)
    {
        number = 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out number),
            JsonValueKind.String => int.TryParse(value.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out number),
            _ => false,
        };
    }

    internal static (string? Description, string? Message) ReadShowPage(string json, List<(string, string?)> rotation)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("context", out var context) || !context.TryGetProperty("server", out var server) ||
                server.ValueKind != JsonValueKind.Object) return (null, null);
            string? description = null, message = null;
            if (server.TryGetProperty("extendedInfo", out var info) && info.ValueKind == JsonValueKind.Object)
            {
                description = PlainText(Text(info, "desc"));
                message = PlainText(Text(info, "message"));
            }
            if (server.TryGetProperty("maps", out var maps) && maps.ValueKind == JsonValueKind.Object &&
                maps.TryGetProperty("maps", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var m in list.EnumerateArray())
                    if (Text(m, "map") is { } map) rotation.Add((map, Text(m, "mapMode")));
            return (description, message);
        }
        catch (JsonException) { return (null, null); }
    }


    internal static IReadOnlyList<ServerPlayer> ReadPlayers(string json)
    {
        var found = new List<ServerPlayer>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("players", out var players) || players.ValueKind != JsonValueKind.Array) return found;
            foreach (var p in players.EnumerateArray())
            {
                if (!p.TryGetProperty("persona", out var persona) || persona.ValueKind != JsonValueKind.Object) continue;
                var user = persona.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object ? u : default;
                var account = user.ValueKind == JsonValueKind.Object ? Text(user, "username") : null;
                var name = Text(persona, "personaName") ?? account;
                if (name is null) continue;
                found.Add(new ServerPlayer(name, 0, null, 0, 0, 0, null)
                {
                    State = PlayerState.TeamUnknown,
                    PersonaId = Text(persona, "personaId") ?? Text(p, "personaId"),
                    ClanTag = Text(persona, "clanTag"),
                    AccountName = account,
                    GravatarMd5 = user.ValueKind == JsonValueKind.Object && Text(user, "gravatarMd5") is { Length: 32 } md5 ? md5 : null,
                });
            }
        }
        catch (JsonException) { }
        return found;
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.String => v.GetString() is { Length: > 0 } s ? s.Trim() : null, JsonValueKind.Number => v.GetRawText(), _ => null }
            : null;

    private static bool Has(string? value, string part) =>
        value is not null && Squash(value).Contains(Squash(part), StringComparison.OrdinalIgnoreCase);

    private static string Squash(string s) => s.Replace(" ", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal);

    private static string? PlainText(string? html) =>
        html is null ? null : System.Net.WebUtility.HtmlDecode(Tags().Replace(html, "")).Trim() is { Length: > 0 } text ? text : null;

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    public static string Tidy(string name) => Spaces().Replace(name, " ").Trim();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
