using System.Xml.Linq;

namespace Snow.LocalServer.Lsx;

internal static class LsxResponses
{
    private static readonly string[] Facilities =
    [
        "ACHIEVEMENT", "ACHIEVEMENT_EVENT", "CHAT_EVENT", "INVITE_EVENT", "BLOCKED_USERS", "BLOCKED_USER_EVENT", "COMMERCE",
        "COMMERCE_EVENT", "CONTENT", "DOWNLOAD_EVENT", "FRIENDS", "FRIENDS_EVENT", "IGO", "IGO_EVENT", "LOGIN_EVENT",
        "ONLINE_STATUS_EVENT", "PERMISSION", "PRESENCE", "PRESENCE_EVENT", "PROFILE_EVENT", "PROGRESSIVE_INSTALLATION",
        "PROGRESSIVE_INSTALLATION_EVENT", "PROFILE", "RESOURCES", "SDK", "UTILITY", "GET_USERID", "XMPP",
    ];

    public const string AllLanguages = "cs_CZ,de_DE,en_US,es_ES,fr_FR,it_IT,ko_KR,pl_PL,pt_BR,ru_RU,zh_TW,ja_JP";

    public static string Challenge(string key) =>
        new XElement("LSX", new XElement("Event", new XAttribute("sender", "EALS"),
            new XElement("Challenge", new XAttribute("build", "release"), new XAttribute("key", key), new XAttribute("version", "10,5,30,15625"))))
            .ToString(SaveOptions.DisableFormatting);

    public static string ChallengeAccepted(string id, string response) =>
        Wrap(id, new XElement("ChallengeAccepted", new XAttribute("response", response)), "EALS");

    public static string Config(string id) =>
        Wrap(id, new XElement("GetConfigResponse",
            Facilities.Select(f => new XElement("Service", new XAttribute("Name", "EbisuSDK"), new XAttribute("Facility", f)))), "EbisuSDK");

    public static string AuthCode(string id, string code) => Wrap(id, new XElement("AuthCode", new XAttribute("value", code)), "Utility");

    public static string AuthToken(string id, string token) => Wrap(id, new XElement("AuthToken", new XAttribute("value", token)), "Utility");

    public static string BlockList(string id) => Wrap(id, new XElement("GetBlockListResponse", new XAttribute("Return", "Success")), "EbisuSDK");

    public static string InternetConnectedState(string id, bool connected) =>
        Wrap(id, new XElement("InternetConnectedState", new XAttribute("connected", connected ? 1 : 0)), "Utility");

    public static string License(string id, string license) =>
        Wrap(id, new XElement("RequestLicenseResponse", new XAttribute("License", license)), "EbisuSDK");

    public static string NoImage(string id) => Wrap(id, new XElement("QueryImageResponse", new XAttribute("Result", 0)), "EbisuSDK");

    public static string NoOffers(string id) => Wrap(id, new XElement("QueryOffersResponse"), "Commerce");

    public static string ProgressiveInstallation(string id, string itemId) =>
        Wrap(id, new XElement("IsProgressiveInstallationAvailableResponse", new XAttribute("Available", "false"), new XAttribute("ItemId", itemId)), "PI");

    public static string ChunkStatus(string id, string itemId) =>
        Wrap(id, new XElement("QueryChunkStatusResponse", new XElement("ChunkStatus",
            new XAttribute("ChunkETA", 0), new XAttribute("TotalETA", 0), new XAttribute("Type", "REQUIRED"), new XAttribute("Progress", 1),
            new XAttribute("Size", 0), new XAttribute("ChunkId", 0), new XAttribute("Name", 0), new XAttribute("ItemId", itemId),
            new XAttribute("State", "INSTALLED"))), "PI");

    public static string PresenceVisibility(string id) => Wrap(id, new XElement("GetPresenceVisibilityResponse", new XAttribute("Visible", "false")), "XMPP");

    public static string WalletBalance(string id) => Wrap(id, new XElement("GetWalletBalanceResponse", new XAttribute("Balance", 0)), "Commerce");

    public static string Settings(string id, string language) =>
        Wrap(id, new XElement("GetSettingsResponse",
            new XAttribute("IsTelemetryEnabled", "true"), new XAttribute("IsAutomaticGameUpdatesEnabled", "false"),
            new XAttribute("Environment", "production"), new XAttribute("IsManualOffline", "false"), new XAttribute("Language", language),
            new XAttribute("IsIGOAvailable", "false"), new XAttribute("IsIGOEnabled", "false")), "EbisuSDK");

    public static string NoContent(string id) => Wrap(id, new XElement("QueryContentResponse"), "EbisuSDK");

    public static string GameInfo(string id, string sender, string value) =>
        Wrap(id, new XElement("GetGameInfoResponse", new XAttribute("GameInfo", value)), sender);

    public static string Setting(string id, string sender, string value) =>
        Wrap(id, new XElement("GetSettingResponse", new XAttribute("Setting", value)), sender);

    public static string VoipStatus(string id, string sender) =>
        Wrap(id, new XElement("GetVoipStatusResponse", new XAttribute("Available", "false"), new XAttribute("Active", "false")), sender);

    public static string ErrorSuccess(string id, string sender) =>
        Wrap(id, new XElement("ErrorSuccess", new XAttribute("Code", 0), new XAttribute("Description", "")), sender);

    public static string Failure(string id, string sender, string description) =>
        Wrap(id, new XElement("ErrorSuccess", new XAttribute("Code", GeneralError), new XAttribute("Description", description)), sender);

    private const int GeneralError = unchecked((int)0xA0000000);

    public static string ChunksInstalled(string id, string sender, XElement request) =>
        Wrap(id, new XElement("AreChunksInstalledResponse",
            new XAttribute("ItemId", request.Attribute("ItemId")?.Value ?? ""), new XAttribute("Installed", "true"),
            request.Elements().Select(e => new XElement(e))), sender);

    public static string AllGameInfo(string id, string sender, LsxGameInfo? game, string language, DateTime systemTimeUtc)
    {
        var version = game?.InstalledVersion ?? "0";
        return Wrap(id, new XElement("GetAllGameInfoResponse",
            new XAttribute("FullGamePurchased", "true"), new XAttribute("FullGameReleased", "true"),
            new XAttribute("InstalledVersion", version), new XAttribute("MaxGroupSize", 16),
            new XAttribute("Languages", game is { Languages.Count: > 0 } ? string.Join(',', game.Languages) : language),
            new XAttribute("Expiration", "0000-00-00T00:00:00"), new XAttribute("UpToDate", "true"), new XAttribute("HasExpiration", "false"),
            new XAttribute("InstalledLanguage", language), new XAttribute("EntitlementSource", "ORIGIN"),
            new XAttribute("AvailableVersion", version), new XAttribute("DisplayName", game?.DisplayName ?? ""),
            new XAttribute("FreeTrial", "false"), new XAttribute("SystemTime", systemTimeUtc.ToString("s", System.Globalization.CultureInfo.InvariantCulture))), sender);
    }

    public static string Presence(string id, string userId, LsxPresence p) =>
        Wrap(id, new XElement("GetPresenceResponse",
            new XAttribute("Title", p.Title ?? ""), new XAttribute("UserId", userId), new XAttribute("Group", ""),
            new XAttribute("MultiplayerId", ""), new XAttribute("RichPresence", p.RichPresence ?? ""),
            new XAttribute("Presence", p.Presence), new XAttribute("TitleId", p.TitleId ?? ""),
            new XAttribute("GamePresence", p.GamePresence ?? ""), new XAttribute("GroupId", ""),
            new XAttribute("SessionId", p.SessionId ?? "")));

    public static string Offers(string id, IEnumerable<LsxOffer> offers)
    {
        var response = new XElement("QueryOffersResponse");
        foreach (var o in offers)
            response.Add(new XElement("Offer",
                new XAttribute("InventorySold", 0), new XAttribute("LocalizedPrice", o.LocalizedPrice ?? o.Price),
                new XAttribute("OriginalPrice", o.OriginalPrice), new XAttribute("DownloadDate", "0000-00-00T00:00:00"),
                new XAttribute("Currency", o.Currency ?? ""), new XAttribute("InventoryAvailable", 0),
                new XAttribute("PurchaseDate", "0000-00-00T00:00:00"), new XAttribute("DownloadSize", 0),
                new XAttribute("bCanPurchase", o.CanPurchase ? "true" : "false"), new XAttribute("Price", o.Price),
                new XAttribute("Type", o.Type ?? ""), new XAttribute("LocalizedOriginalPrice", o.LocalizedOriginalPrice ?? o.OriginalPrice),
                new XAttribute("InventoryCap", 0), new XAttribute("Description", o.Description ?? ""),
                new XAttribute("bHidden", o.Hidden ? "true" : "false"), new XAttribute("PlayableDate", o.PlayableDate ?? ""),
                new XAttribute("Name", o.Name), new XAttribute("ImageId", ""), new XAttribute("bIsDiscounted", o.Discounted ? "true" : "false"),
                new XAttribute("OfferId", o.OfferId), new XAttribute("bIsOwned", o.Owned ? "true" : "false")));
        return Wrap(id, response, "Commerce");
    }

    public static string Profile(string id, string userId, string personaId, string persona, string country, string avatarPath = "") =>
        Wrap(id, new XElement("GetProfileResponse",
            new XAttribute("UserId", userId), new XAttribute("GeoCountry", country), new XAttribute("UserIndex", 0),
            new XAttribute("IsSubscriber", "false"), new XAttribute("PersonaId", personaId), new XAttribute("SubscriberLevel", 0),
            new XAttribute("Persona", persona), new XAttribute("Country", country), new XAttribute("CommerceCurrency", Currency(country)),
            new XAttribute("IsUnderAge", "false"), new XAttribute("AvatarId", avatarPath), new XAttribute("CommerceCountry", country),
            new XAttribute("IsTrialSubscriber", "false"), new XAttribute("IsSteamSubscriber", "false"),
            new XAttribute("PlatformUserId", 0), new XAttribute("PlatformDisplayName", "")), "EbisuSDK");

    public static string Currency(string country)
    {
        try { return new System.Globalization.RegionInfo(country).ISOCurrencySymbol; }
        catch (ArgumentException) { return "USD"; }
    }

    public static string Friends(string id, string responseName, IEnumerable<LsxFriend> friends, HashSet<string>? only)
    {
        var response = new XElement(responseName);
        var listed = friends.Where(f => only is null || only.Contains(f.UserId)).ToList();
        foreach (var f in listed)
            response.Add(new XElement("Friend",
                new XAttribute("TitleId", f.Presence.TitleId ?? ""), new XAttribute("MultiplayerId", ""),
                new XAttribute("Persona", f.Persona), new XAttribute("RichPresence", f.Presence.RichPresence ?? ""),
                new XAttribute("GamePresence", f.Presence.GamePresence ?? ""), new XAttribute("Title", f.Presence.Title ?? ""),
                new XAttribute("UserId", f.UserId), new XAttribute("PersonaId", f.PersonaId),
                new XAttribute("AvatarId", "user:" + f.UserId), new XAttribute("Group", ""), new XAttribute("GroupId", ""),
                new XAttribute("Presence", f.Presence.Presence), new XAttribute("State", only is null ? "MUTUAL" : "NONE"),
                new XAttribute("Platform", "EA")));
        foreach (var unknown in (only ?? []).Where(u => listed.All(f => f.UserId != u)).Order(StringComparer.Ordinal))
            response.Add(new XElement("Friend",
                new XAttribute("UserId", unknown), new XAttribute("PersonaId", 0), new XAttribute("Persona", "------"), new XAttribute("AvatarId", ""),
                new XAttribute("Group", ""), new XAttribute("GroupId", ""), new XAttribute("Presence", "UNKNOWN"), new XAttribute("State", "NONE"),
                new XAttribute("TitleId", ""), new XAttribute("Title", ""), new XAttribute("MultiplayerId", ""), new XAttribute("RichPresence", ""),
                new XAttribute("GamePresence", ""), new XAttribute("Platform", "UNKNOWN")));
        return Wrap(id, response);
    }

    public static string Image(string id, string imageId, int width, int height, string path) =>
        Wrap(id, new XElement("QueryImageResponse", new XAttribute("Result", 0),
            new XElement("Image", new XAttribute("ImageId", imageId), new XAttribute("Width", width),
                new XAttribute("Height", height), new XAttribute("ResourcePath", path))), "EbisuSDK");

    private static string Wrap(string id, XElement body, string sender = "XMPP") =>
        new XElement("LSX", new XElement("Response", new XAttribute("sender", sender), new XAttribute("id", id), body))
            .ToString(SaveOptions.DisableFormatting);
}
