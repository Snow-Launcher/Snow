using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Snow.LocalServer.Lsx;

public sealed class LsxServer : IDisposable
{
    public const int DefaultPort = 3216;

    private static readonly Regex EmptyDuplicateAttribute = new(@"\s([\w:.-]+)=""""(?=\s+\1="")", RegexOptions.CultureInvariant);

    private readonly LsxAccount _account;
    private readonly bool _verbose;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public LsxServer(LsxAccount account, bool verbose = false)
    {
        _account = account;
        _verbose = verbose;
    }

    public void Start(int port = DefaultPort)
    {
        if (_listener is not null) return;
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        _cts = new CancellationTokenSource();
        _listener = listener;
        _ = AcceptLoopAsync(_cts.Token);
    }

    public bool IsListening => _listener is not null;

    public void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }

    public void Dispose() => Stop();

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    private void Log(string m) { if (_verbose) Console.Error.WriteLine($"[lsx] {m}"); }
    private static string Trunc(string s) => s.Length <= 300 ? s : s[..300] + "…";

    public event Action<Exception>? AcceptLoopFailed;

    public event Action<string, string>? UnknownRequest;

    private readonly HashSet<string> _unknownSeen = new(StringComparer.Ordinal);

    private void ReportUnknown(string name, XElement inner, string contentId)
    {
        lock (_unknownSeen) if (!_unknownSeen.Add($"{contentId}/{name}")) return;
        UnknownRequest?.Invoke(contentId, Shorten(Redacted(inner).ToString(SaveOptions.DisableFormatting), 1500));
    }

    internal static XElement Redacted(XElement element)
    {
        var copy = new XElement(element);
        foreach (var attribute in copy.DescendantsAndSelf().Attributes())
            if (SecretName(attribute.Name.LocalName)) attribute.Value = "(hidden)";
        foreach (var e in copy.DescendantsAndSelf().Where(e => !e.HasElements && SecretName(e.Name.LocalName)))
            e.Value = "(hidden)";
        return copy;
    }

    private static readonly string[] SecretParts = ["token", "code", "password", "ticket", "key", "secret"];

    private static bool SecretName(string name) => SecretParts.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));

    private static readonly TimeSpan FirstAcceptBackoff = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan MaxAcceptBackoff = TimeSpan.FromSeconds(2);

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        var listener = _listener!;
        var backoff = TimeSpan.Zero;
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
                backoff = TimeSpan.Zero;
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex)
            {
                backoff = backoff == TimeSpan.Zero ? FirstAcceptBackoff : TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxAcceptBackoff.Ticks));
                Log($"accept failed ({ex.SocketErrorCode}: {ex.Message}); retrying in {backoff.TotalMilliseconds:0} ms");
                try { await Task.Delay(backoff, ct); }
                catch (OperationCanceledException) { break; }
                continue;
            }
            catch (Exception ex)
            {
                Log($"accept loop stopped: {ex}");
                if (ReferenceEquals(_listener, listener)) Stop();
                AcceptLoopFailed?.Invoke(ex);
                break;
            }
            _ = HandleClientAsync(client, ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        try
        {
            using (client)
            {
                Log("client connected on :3216");
                var stream = client.GetStream();
                stream.ReadTimeout = 3_600_000;
                stream.WriteTimeout = 3_600_000;

                var challengeKey = LsxCipher.NewChallengeKey();
                await WriteAsync(stream, LsxResponses.Challenge(challengeKey), ct);

                var helloRaw = await ReadAsync(stream, ct);
                Log($"hello: {Trunc(helloRaw)}");
                var request = ParseLogged(helloRaw)?.Element("Request");
                var cr = request?.Element("ChallengeResponse");
                if (cr is null) { Log("no <ChallengeResponse> in hello; closing"); return; }

                var id = request!.Attribute("id")?.Value ?? "0";
                var response = cr.Attribute("response")?.Value ?? "";
                var key = cr.Attribute("key")?.Value ?? "";
                var version = cr.Attribute("version")?.Value is { Length: > 0 } announced ? announced : null;
                var contentId = cr.Elements().FirstOrDefault(e => e.Name.LocalName == "ContentId")?.Value ?? "";
                Log($"ChallengeResponse version={version} contentId={contentId}");

                if (!LsxCipher.Check(response, challengeKey))
                { Log("challenge check FAILED (crypto/key mismatch); closing"); return; }

                var newResponse = LsxCipher.ChallengeAnswer(key);

                ushort? seed = version switch
                {
                    "2" => (ushort)0,
                    "3" => (ushort)((newResponse[0] << 8) | newResponse[1]),
                    _ => null,
                };
                if (seed is null) { Log($"unknown encryption version '{version}'; closing"); return; }
                var streamKey = LsxCipher.MakeKey(seed.Value);
                Log($"handshake OK (version={version}); serving requests");

                await WriteAsync(stream, LsxResponses.ChallengeAccepted(id, newResponse), ct);

                _account.OnGameConnected?.Invoke(contentId);
                try
                {
                    while (client.Connected && !ct.IsCancellationRequested)
                    {
                        var raw = await ReadAsync(stream, ct);
                        if (raw.Length == 0) break;

                        string reply;
                        try { reply = await HandleRequestAsync(ParseLogged(LsxCipher.Decrypt(raw, streamKey)), contentId); }
                        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                        {
                            Log($"request failed, left unanswered: {ex.GetType().Name}: {ex.Message}");
                            continue;
                        }
                        if (reply.Length == 0) continue;

                        var payload = LsxCipher.Encrypt(reply, streamKey);
                        await WriteAsync(stream, payload, ct);
                    }
                    Log("client disconnected");
                }
                finally { _account.OnGameDisconnected?.Invoke(contentId); }
            }
        }
        catch (Exception ex) { Log($"client ended: {ex.Message}"); }
    }

    private async Task<string> HandleRequestAsync(XElement? lsx, string contentId)
    {
        var request = lsx?.Element("Request");
        var inner = request?.Elements().FirstOrDefault();
        if (request is null || inner is null) { Log("<- (unparsable/empty request)"); return string.Empty; }

        var id = request.Attribute("id")?.Value ?? "0";
        string? Attr(string name) => inner.Attribute(name)?.Value;

        var name = inner.Name.LocalName;
        var recipient = request.Attribute("recipient")?.Value is { Length: > 0 } to ? to : "EbisuSDK";
        if (_verbose) Log($"   {Shorten(inner.ToString(SaveOptions.DisableFormatting), 600)}");
        var reply = AnsweredBy(await DispatchAsync(name, inner, id, recipient, contentId, Attr), recipient);
        if (_verbose && reply.Length is > 0 and < 1500 && name != "QueryImage") Log($"   -> {Shorten(reply.Replace("\r", "").Replace("\n", " "), 600)}");
        Log(reply.Length == 0 ? $"<- {name}  -> (no response)" : $"<- {name}  -> {reply.Length}b");
        return reply;
    }

    private async Task<string> DispatchAsync(string name, XElement inner, string id, string recipient, string contentId,
        Func<string, string?> Attr)
    {
        var game = GameInfo(contentId);
        switch (name)
        {
            case "GetConfig": return LsxResponses.Config(id);
            case "GetAuthCode":
                return LsxResponses.AuthCode(id, await _account.GetAuthCodeAsync(Attr("ClientId") ?? Attr("UserId") ?? ""));
            case "GetBlockList": return LsxResponses.BlockList(id);
            case "GetGameInfo":
                return Attr("GameInfoId") switch
                {
                    "FREETRIAL" => LsxResponses.GameInfo(id, "EbisuSDK", "false"),
                    "UPTODATE" => LsxResponses.GameInfo(id, "EbisuSDK", "true"),
                    "INSTALLED_LANGUAGE" => LsxResponses.GameInfo(id, "EbisuSDK", Language(contentId)),
                    "LANGUAGES" when game is { Languages.Count: > 0 } => LsxResponses.GameInfo(id, recipient, string.Join(',', game.Languages)),
                    "FULLGAME_PURCHASED" or "FULLGAME_RELEASED" => LsxResponses.GameInfo(id, recipient, "true"),
                    "INSTALLED_VERSION" or "AVAILABLE_VERSION" => LsxResponses.GameInfo(id, recipient, game?.InstalledVersion ?? "0"),
                    "DISPLAY_NAME" when game is not null => LsxResponses.GameInfo(id, recipient, game.DisplayName),
                    _ => LsxResponses.GameInfo(id, "EbisuSDK", LsxResponses.AllLanguages),
                };
            case "GetInternetConnectedState":
                return LsxResponses.InternetConnectedState(id, _account.IsOnlineAsync is not { } online || await online().ConfigureAwait(false));
            case "GetPresence": return await OwnPresenceResponseAsync(id);
            case "GetProfile":
            {
                var me = await IdentityAsync().ConfigureAwait(false);
                return LsxResponses.Profile(id, me.UserId, _account.PersonaId, _account.PlayerName, me.Country, await OwnAvatarPathAsync(me.UserId));
            }
            case "RequestLicense":
                var license = await _account.GetLicenseAsync(
                    new LsxLicenseRequest(contentId, Attr("RequestTicket") ?? "", Attr("TicketEngine") ?? ""));
                return LsxResponses.License(id, license);
            case "GetSetting":
                return Attr("SettingId") switch
                {
                    "ENVIRONMENT" => LsxResponses.Setting(id, "EbisuSDK", "production"),
                    "LANGUAGE" => LsxResponses.Setting(id, recipient, Language(contentId)),
                    "IS_IGO_AVAILABLE" or "IS_IGO_ENABLED" => LsxResponses.Setting(id, "EbisuSDK", "false"),
                    _ => string.Empty,
                };
            case "QueryFriends": return await FriendsResponseAsync(id, "QueryFriendsResponse", null);
            case "QueryImage":
                if (_verbose) Log($"   {inner}");
                return await ImageResponseAsync(id, Attr("ImageId") ?? "", Attr("Width"), Attr("Height")) ?? LsxResponses.NoImage(id);
            case "QueryPresence":
                var asked = inner.Descendants().Where(e => !e.HasElements).Select(e => e.Value.Trim()).Where(v => v.Length > 0).ToHashSet();
                return await FriendsResponseAsync(id, "QueryPresenceResponse", asked);
            case "SetPresence":
                _account.OnSetPresence?.Invoke(new LsxPresence(Attr("Presence") ?? "INGAME", Attr("RichPresence"),
                    Attr("GamePresence"), Attr("SessionId")));
                return LsxResponses.ErrorSuccess(id, "XMPP");
            case "GetAuthToken": return LsxResponses.AuthToken(id, await _account.GetAuthTokenAsync());

            case "QueryEntitlements": return await BuildQueryEntitlementsAsync(id, Attr("Group"));
            case "GetAllGameInfo": return LsxResponses.AllGameInfo(id, recipient, game, Language(contentId), DateTime.UtcNow);
            case "GetVoipStatus": return LsxResponses.VoipStatus(id, recipient);
            case "AreChunksInstalled": return LsxResponses.ChunksInstalled(id, recipient, inner);
            case "SelectStore" or "QueryAchievements" or "GrantAchievement" or "ShowIGOWindow": return LsxResponses.ErrorSuccess(id, recipient);
            case "IsProgressiveInstallationAvailable": return LsxResponses.ProgressiveInstallation(id, Attr("ItemId") ?? "");
            case "QueryOffers": return await OffersResponseAsync(id, inner) ?? LsxResponses.NoOffers(id);
            case "SetDownloaderUtilization": return LsxResponses.ErrorSuccess(id, "PI");
            case "QueryChunkStatus": return LsxResponses.ChunkStatus(id, Attr("ItemId") ?? "");
            case "GetPresenceVisibility": return LsxResponses.PresenceVisibility(id);
            case "GetWalletBalance": return LsxResponses.WalletBalance(id);
            case "GetSettings": return LsxResponses.Settings(id, Language(contentId));
            case "QueryContent": return LsxResponses.NoContent(id);
            case "StartGame" when _account.StartGameAsync is { } start:
                return await start(new LsxStartGame(Attr("GameId") ?? "", Attr("MultiplayerId") ?? "", Attr("CommandLine") ?? "")).ConfigureAwait(false) is { } problem
                    ? LsxResponses.Failure(id, recipient, problem)
                    : LsxResponses.ErrorSuccess(id, recipient);

            default:
                ReportUnknown(name, inner, contentId);
                return string.Empty;
        }
    }

    private async Task<string> OwnPresenceResponseAsync(string id) =>
        LsxResponses.Presence(id, (await IdentityAsync().ConfigureAwait(false)).UserId, _account.GetOwnPresence?.Invoke() ?? new LsxPresence("ONLINE"));

    private LsxGameInfo? GameInfo(string contentId)
    {
        try { return contentId.Length == 0 ? null : _account.GetGameInfo?.Invoke(contentId); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Log($"game info unavailable: {ex.Message}");
            return null;
        }
    }

    private string Language(string contentId)
    {
        try { return _account.GetLanguage?.Invoke(contentId) is { Length: > 0 } locale ? locale : "en_US"; }
        catch (Exception ex) { Log($"language unavailable: {ex.Message}"); return "en_US"; }
    }

    private Task<string> OwnAvatarPathAsync(string userId)
    {
        var image = "user:" + userId;
        if (_account.GetImagePathAsync is { } get)
            foreach (var size in OwnAvatarSizes)
                _ = get(image, size, size).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
        return Task.FromResult(image);
    }

    private static readonly int[] OwnAvatarSizes = [208, 416];

    private static string AnsweredBy(string reply, string recipient)
    {
        const string marker = "<Response ";
        var at = reply.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0) return reply;
        var tagEnd = reply.IndexOf('>', at);
        if (tagEnd < 0) return reply;
        var tag = reply[at..tagEnd];
        var sender = System.Text.RegularExpressions.Regex.Replace(tag, "sender=\"[^\"]*\"", $"sender=\"{System.Security.SecurityElement.Escape(recipient)}\"");
        return reply[..at] + sender + reply[tagEnd..];
    }

    private Task<LsxIdentity>? _identity;
    private readonly object _identityLock = new();

    private async Task<LsxIdentity> IdentityAsync()
    {
        var fallback = new LsxIdentity(_account.UserId, "US");
        if (_account.GetIdentityAsync is not { } get) return fallback;
        Task<LsxIdentity> task;
        lock (_identityLock) task = _identity ??= get();
        try { return await task.ConfigureAwait(false); }
        catch (Exception ex)
        {
            lock (_identityLock) if (_identity == task) _identity = null;
            Log($"identity unavailable ({ex.Message}); answering as user {fallback.UserId}");
            return fallback;
        }
    }

    private async Task<string?> ImageResponseAsync(string id, string imageId, string? width, string? height)
    {
        if (_account.GetImagePathAsync is not { } get || imageId.Length == 0) return null;
        _ = int.TryParse(width, out var w);
        _ = int.TryParse(height, out var h);
        string? path;
        try { path = await get(imageId, w, h).ConfigureAwait(false); }
        catch (Exception ex) { Log($"image {imageId} unavailable: {ex.Message}"); return null; }
        return path is null ? null : LsxResponses.Image(id, imageId, w, h, path);
    }

    private volatile string? _masterTitleId;

    private async Task<string?> OffersResponseAsync(string id, XElement request)
    {
        if (_account.GetOffersAsync is not { } get) return null;
        var title = request.Elements("FilterMasterTitleIds").Select(e => e.Value.Trim()).FirstOrDefault(v => v.Length > 0);
        if (title is not null) _masterTitleId = title;
        title ??= _masterTitleId;
        if (title is null) return null;
        var offerIds = request.Elements("FilterOffers").Select(e => e.Value.Trim()).Where(v => v.Length > 0).ToList();
        try { return LsxResponses.Offers(id, await get(title, offerIds).ConfigureAwait(false)); }
        catch (Exception ex) { Log($"offers unavailable: {ex.Message}"); return null; }
    }

    private async Task<string> FriendsResponseAsync(string id, string responseName, HashSet<string>? only)
    {
        IReadOnlyList<LsxFriend> friends = Array.Empty<LsxFriend>();
        if (_account.GetFriendsAsync is { } get)
        {
            try { friends = await get().ConfigureAwait(false); }
            catch (Exception ex) { Log($"friends unavailable: {ex.Message}"); }
        }
        return LsxResponses.Friends(id, responseName, friends, only);
    }

    private async Task<string> BuildQueryEntitlementsAsync(string id, string? group)
    {
        var entitlements = await _account.GetEntitlementsAsync(group);
        var sb = new StringBuilder();
        sb.Append("<LSX><Response id=\"").Append(Esc(id)).Append("\" sender=\"Commerce\"><QueryEntitlementsResponse>");
        foreach (var e in entitlements)
        {
            sb.Append("<Entitlements")
              .Append(" EntitlementId=\"").Append(Esc(e.EntitlementId)).Append('"')
              .Append(" EntitlementTag=\"").Append(Esc(e.EntitlementTag)).Append('"')
              .Append(" Group=\"").Append(Esc(string.IsNullOrEmpty(e.GroupName) ? group ?? "" : e.GroupName)).Append('"')
              .Append(" ItemId=\"").Append(Esc(e.ItemId)).Append('"')
              .Append(" Type=\"").Append(Esc(Or(e.EntitlementType, "DEFAULT"))).Append('"')
              .Append(" Source=\"").Append(Esc(Or(e.EntitlementSource, "ORIGIN"))).Append('"')
              .Append(" GrantDate=\"").Append(Esc(Or(e.GrantDate, "0000-00-00T00:00:00"))).Append('"')
              .Append(" LastModifiedDate=\"").Append(Esc(Or(e.LastModifiedDate, "0000-00-00T00:00:00"))).Append('"')
              .Append(" Expiration=\"").Append(Esc(Or(e.TerminationDate, "0000-00-00T00:00:00"))).Append('"')
              .Append(" UseCount=\"").Append(e.UseCount).Append('"')
              .Append(" Version=\"").Append(e.Version).Append('"')
              .Append(" ResourceId=\"\" />");
        }
        sb.Append("</QueryEntitlementsResponse></Response></LSX>");
        return sb.ToString();
    }

    private static string Or(string value, string fallback) => string.IsNullOrEmpty(value) ? fallback : value;
    private static string Esc(string value) => System.Security.SecurityElement.Escape(value) ?? "";

    private XElement? ParseLogged(string frame)
    {
        var lsx = ParseFrame(frame, out var error);
        if (error is not null) Log($"unparsable frame ({error}): {Trunc(frame)}");
        return lsx;
    }

    internal static XElement? ParseFrame(string frame, out string? error)
    {
        error = null;
        var text = frame.AsSpan().Trim("\uFEFF\0 \t\r\n");
        if (text.IsEmpty) return null;
        try
        {
            var root = ParseToleratingEmptyDuplicates(text.ToString()).Root;
            if (root?.Name.LocalName == "LSX") return root;
            error = $"root element is <{root?.Name.LocalName}>, not <LSX>";
            return null;
        }
        catch (System.Xml.XmlException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private static XDocument ParseToleratingEmptyDuplicates(string xml)
    {
        try
        {
            return XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException) when (EmptyDuplicateAttribute.IsMatch(xml))
        {
            return XDocument.Parse(EmptyDuplicateAttribute.Replace(xml, ""));
        }
    }

    private static async Task<string> ReadAsync(NetworkStream stream, CancellationToken ct)
    {
        var frame = new List<byte>();
        var one = new byte[1];
        while (await stream.ReadAsync(one.AsMemory(0, 1), ct) > 0 && one[0] != 0)
            frame.Add(one[0]);
        return Encoding.UTF8.GetString(frame.ToArray());
    }

    private static async Task WriteAsync(NetworkStream stream, string text, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text + "\0"), ct);
    }
}
