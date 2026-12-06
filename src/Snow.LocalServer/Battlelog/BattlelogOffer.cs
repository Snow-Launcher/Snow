using System.Text.Json.Nodes;

namespace Snow.LocalServer.Battlelog;

public sealed record BattlelogOffer(string OfferId, string DisplayName, bool BaseGame, bool Installed, string ContentId = "", string Version = "0")
{
    public static string StatusJson(IReadOnlyList<BattlelogOffer> offers, bool playing) =>
        new JsonObject
        {
            ["offers"] = new JsonArray(offers.Select(o => (JsonNode)new JsonObject
            {
                ["offerId"] = o.OfferId,
                ["contentId"] = o.ContentId,
                ["softwareId"] = "",
                ["displayName"] = o.DisplayName,
                ["contentType"] = o.BaseGame ? "BASE_GAME" : "PDLC",
                ["progress"] = o.Installed ? 1 : 0,
                ["state"] = o.Installed ? "INSTALLED" : "NOT_INSTALLED",
                ["playState"] = o.BaseGame && playing ? "PLAYING" : "READY_TO_PLAY",
                ["updateAvailable"] = "false",
                ["localVersion"] = o.Version,
            }).ToArray()),
        }.ToJsonString();

    public static string NotFoundJson(string masterTitleId) =>
        new JsonObject { ["masterTitleId"] = masterTitleId, ["error"] = "OFFERS_NOT_FOUND" }.ToJsonString();
}
