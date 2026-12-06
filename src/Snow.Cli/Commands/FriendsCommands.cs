namespace Snow.Cli;

internal sealed class FriendsCommands(SnowSession session, FriendsHub friendsHub, FriendLocator friendLocator, GameResolver gameResolver, LaunchServiceFactory launchFactory)
{
    internal async Task<int> PlayerAsync(string[] args)
    {
        var name = string.Join(' ', args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)));
        if (name.Length == 0) { Console.Error.WriteLine("Usage: snow player <EA name>"); return 2; }
        try
        {
            if (await friendsHub.FindPlayerAsync(name) is not { } player) { Console.Error.WriteLine($"No EA player called '{name}'."); return 1; }
            if (await friendsHub.GetProfileAsync(player.Pd) is not { } profile) { Console.Error.WriteLine($"EA returned no profile for {player.DisplayName}."); return 1; }
            if (args.Contains("--json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(profile, CliJson.Indented)); return 0; }

            var relation = profile.Player.Relationship switch { "FRIEND" => "your friend", "SELF" => "you", _ => "not your friend" };
            Console.WriteLine($"{profile.Player.DisplayName} ({relation}), id {profile.Player.Pd}");
            Console.WriteLine();
            var games = profile.Games.ToList();
            var addons = profile.Addons.ToList();
            var extras = profile.Extras.ToList();
            if (profile.Owned.Count == 0) Console.WriteLine("Games: none shown (hidden by their privacy settings, or none on EA).");
            else
            {
                Console.WriteLine($"Games ({games.Count}):");
                foreach (var g in games) Console.WriteLine($"  {g.Name}");
                if (addons.Count > 0)
                {
                    Console.WriteLine($"Add-ons ({addons.Count}):");
                    foreach (var a in addons) Console.WriteLine($"  {a.Name}{(a.BaseGameElsewhere ? "   (Steam or Epic Games)" : "")}");
                }
                if (extras.Count > 0) Console.WriteLine($"Betas and extras: {string.Join(", ", extras.Select(e => e.Name))}");
                Console.WriteLine("Games bought on Steam or Epic don't show.");
            }
            Console.WriteLine();
            if (profile.Friends.Count == 0) Console.WriteLine("Friends: none shown (hidden by their privacy settings, or none).");
            else
            {
                Console.WriteLine($"Friends ({profile.FriendsTotal}{(profile.MutualFriends > 0 ? $", {profile.MutualFriends} in common" : "")}):");
                foreach (var f in profile.Friends)
                    Console.WriteLine($"  {f.DisplayName}{f.Relationship switch { "SELF" => "   (you)", "FRIEND" => "   (your friend)", _ => "" }}");
            }
            return 0;
        }
        catch (NotSignedInException ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    internal async Task<int> FriendsCommandAsync(string[] args)
    {
        var password = CliSupport.ValueAfter(args, "--password") ?? CliSupport.ValueAfter(args, "--pw");
        var valued = new[] { CliSupport.ValueAfter(args, "--wait"), CliSupport.ValueAfter(args, "--playing"), password };
        var words = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal) && !valued.Contains(a)).ToList();
        var action = words.Count > 0 ? words[0].ToLowerInvariant() : "list";
        var target = words.Count > 1 ? string.Join(' ', words.Skip(1)) : null;
        var hub = friendsHub;

        static int Report(FriendActionResult r)
        {
            if (r.Ok) { Console.WriteLine(r.Message); return 0; }
            Console.Error.WriteLine(r.Message);
            foreach (var p in r.Candidates.Take(10)) Console.Error.WriteLine($"  {p.DisplayName,-40} id={p.Pd}");
            return 1;
        }

        try
        {
            switch (action)
            {
                case "list":
                {
                    var all = await hub.GetAsync();
                    if (args.Contains("--json"))
                    {
                        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(all, CliJson.Indented));
                        return 0;
                    }
                    if (all.Incoming.Count > 0)
                    {
                        Console.WriteLine($"Friend requests for you ({all.Incoming.Count}):  snow friends accept|decline <name>");
                        foreach (var r in all.Incoming) Console.WriteLine($"  {r.Player.DisplayName}");
                        Console.WriteLine();
                    }
                    if (all.Outgoing.Count > 0)
                    {
                        Console.WriteLine($"Requests you sent ({all.Outgoing.Count}):");
                        foreach (var r in all.Outgoing) Console.WriteLine($"  {r.Player.DisplayName}");
                        Console.WriteLine();
                    }
                    Console.WriteLine($"Friends ({all.Friends.Count}):");
                    foreach (var f in all.Friends.OrderBy(f => f.DisplayName, StringComparer.OrdinalIgnoreCase)) Console.WriteLine($"  {f.DisplayName}");
                    if (all.Blocked.Count > 0) Console.WriteLine($"\nBlocked: {string.Join(", ", all.Blocked.Select(b => b.DisplayName))}");
                    Console.WriteLine("\nWho's online: snow friends online");
                    return 0;
                }

                case "online":
                case "watch":
                    return await FriendsPresenceAsync(hub, session, action == "watch",
                        int.TryParse(CliSupport.ValueAfter(args, "--wait"), out var w) ? w : 5, args.Contains("--json"),
                        args.Contains("--include-me"), CliSupport.ValueAfter(args, "--playing"));

                case "join":
                    if (target is null) { Console.Error.WriteLine("Usage: snow friends join <name> [--password <p>] [--server-only] [--spectate]"); return 2; }
                    return await JoinFriendAsync(hub, session, target, password,
                        squad: !args.Contains("--server-only"), spectate: args.Contains("--spectate"));

                case "search":
                {
                    if (target is null) { Console.Error.WriteLine("Usage: snow friends search <name>"); return 2; }
                    IReadOnlyList<Snow.Content.Social.EaPlayer> found;
                    try { found = await hub.SearchAsync(target); }
                    catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                    {
                        Console.Error.WriteLine(ex.Message);
                        return 1;
                    }
                    if (found.Count == 0)
                    {
                        Console.WriteLine($"No EA player matches '{target}'. Use their full EA ID (EA's search finds no partial names right now).");
                        return 1;
                    }
                    foreach (var p in found)
                        Console.WriteLine($"  {p.DisplayName,-40} id={p.Pd}{(p.Relationship is "FRIEND" ? "  (friend)" : "")}");
                    return 0;
                }

                case "add":
                    if (target is null) { Console.Error.WriteLine("Usage: snow friends add <name|id>"); return 2; }
                    var added = await hub.SendRequestAsync(target);
                    if (!added.Ok && added.Player is null) { Report(added); Console.Error.WriteLine("Add one by id: snow friends add <id>"); return 1; }
                    return Report(added);

                case "block":
                    if (target is null) { Console.Error.WriteLine("Usage: snow friends block <name|id>"); return 2; }
                    return Report(await hub.BlockAsync(target));

                case "unblock":
                {
                    if (target is null) { Console.Error.WriteLine("Usage: snow friends unblock <name|id>"); return 2; }
                    var unblocked = await hub.UnblockAsync(target);
                    if (!unblocked.Ok && unblocked.Player is null && unblocked.Candidates.Count > 0)
                    {
                        Console.Error.WriteLine(unblocked.Message);
                        Console.Error.WriteLine($"Blocked: {string.Join(", ", unblocked.Candidates.Select(p => p.DisplayName))}");
                        return 1;
                    }
                    return Report(unblocked);
                }

                case "accept":
                case "decline":
                case "cancel":
                {
                    if (target is null) { Console.Error.WriteLine($"Usage: snow friends {action} <name|id>"); return 2; }
                    var answer = action switch { "accept" => RequestAnswer.Accept, "decline" => RequestAnswer.Decline, _ => RequestAnswer.Cancel };
                    var result = await hub.AnswerAsync(answer, target);
                    if (!result.Ok && result.Player is null && result.Candidates.Count > 0)
                    {
                        Console.Error.WriteLine(result.Message);
                        Console.Error.WriteLine($"Pending: {string.Join(", ", result.Candidates.Select(p => p.DisplayName))}");
                        return 1;
                    }
                    return Report(result);
                }

                default:
                    Console.Error.WriteLine("Usage: snow friends [list|online|watch|join|search|add|accept|decline|cancel|block|unblock] ... (see: snow friends --help)");
                    return 2;
            }
        }
        catch (NotSignedInException ex) { Console.Error.WriteLine(ex.Message); return 1; }
        catch (SalGraphQlException ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    private async Task<int> JoinFriendAsync(FriendsHub hub, SnowSession snowSession, string name, string? password, bool squad, bool spectate)
    {
        PresenceSession presence;
        try { presence = await hub.OpenPresenceAsync(); }
        catch (Exception ex) when (ex is Snow.Content.Social.Presence.PresenceException or HttpRequestException or IOException or System.Net.Sockets.SocketException)
        {
            Console.Error.WriteLine($"Couldn't reach EA's presence service: {ex.Message}");
            return 1;
        }
        FriendStatus? friend;
        await using (presence)
        {
            var match = presence.People.Values.FirstOrDefault(p => FriendsHub.Matches(p, name));
            if (match is null) { Console.Error.WriteLine($"'{name}' isn't one of your friends. See: snow friends"); return 1; }
            await WaitForFirstReportsAsync(presence, new[] { match.Pd }, TimeSpan.FromSeconds(4));
            friend = presence.Statuses.First(s => s.Player.Pd == match.Pd);
        }
        Console.WriteLine($"{friend.Player.DisplayName}: {friend.Status}");

        var located = await friendLocator.LocateAsync(new[] { friend }, ConsoleReporter.Instance);
        var at = located.Count > 0 ? located[0] : null;
        if (at is null)
        {
            Console.Error.WriteLine(friend.Online
                ? $"Couldn't find which server {friend.Player.DisplayName} is on (not on Battlelog or bflist, and not sharing it through Snow)."
                : $"{friend.Player.DisplayName} isn't online.");
            return 1;
        }
        Console.WriteLine($"{friend.Player.DisplayName} is on {at.Game.ToUpperInvariant()}: {at.ServerName ?? at.Server}  [{at.Source}]");
        if (at.Password == true && password is null)
        {
            Console.Error.WriteLine("That server needs a password. Pass it with --password <p>.");
            return 1;
        }

        var command = at.Game == "vu"
            ? new HostCommand("join-vu", Server: at.Server, Password: password, Spectate: spectate)
            : new HostCommand("join", Game: at.Game, Server: at.Server, Password: password, Role: spectate ? "spectator" : "soldier",
                FriendPersonaId: squad ? at.PersonaId : null);
        if (squad && at.Game != "vu" && at.PersonaId is null) Console.WriteLine("(Their soldier isn't known, so you join the server, not their squad.)");

        using var cts = new CancellationTokenSource();
        using var stopSignals = CliSupport.StopOnSignals(cts);
        if (await HostControl.TryRunAsync(command, ConsoleReporter.Instance, cts.Token) is { } hosted) return hosted;
        var launcher = launchFactory.Create();
        if (at.Game == "vu") return await launcher.JoinVuAsync(at.Server, password, spectate, ConsoleReporter.Instance, cts.Token) ? 0 : 1;
        var profile = await gameResolver.ResolveAsync(at.Game, ConsoleReporter.Instance, cts.Token);
        if (profile is null) { Console.Error.WriteLine($"You don't own {at.Game.ToUpperInvariant()} (or Snow can't resolve it)."); return 1; }
        return await launcher.JoinAsync(profile, at.Server, password, command.Role, viaEaApp: false, verbose: false,
            ConsoleReporter.Instance, command.FriendPersonaId, cts.Token) ? 0 : 1;
    }

    private async Task<int> FriendsPresenceAsync(FriendsHub hub, SnowSession snowSession, bool watch, int waitSeconds, bool json, bool includeMe, string? playing)
    {
        PresenceSession session;
        try { session = await hub.OpenPresenceAsync(includeMe, playing); }
        catch (Exception ex) when (ex is Snow.Content.Social.Presence.PresenceException or HttpRequestException or IOException or System.Net.Sockets.SocketException
                                       or System.Security.Authentication.AuthenticationException)
        {
            Console.Error.WriteLine($"Couldn't connect to EA's presence service: {ex.Message}");
            return 1;
        }

        await using (session)
        {
            if (watch)
            {
                var seen = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>();
                session.Book.Changed += p =>
                {
                    if (seen.TryAdd(p.Pd, 0) && !PresenceBook.IsOnline(p)) return;
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {session.People[p.Pd].DisplayName}: {PresenceBook.Describe(p)}");
                };
                Console.WriteLine($"Following {session.People.Count} friends. Press Ctrl+C to stop.");
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(session.Lost);
                using var stopSignals = CliSupport.StopOnSignals(cts);
                try { await Task.Delay(Timeout.Infinite, cts.Token); } catch (OperationCanceledException) { }
                if (session.LostReason is { } reason) Console.Error.WriteLine($"Presence connection lost: {reason}");
                return 0;
            }

            await WaitForFirstReportsAsync(session, session.People.Keys, TimeSpan.FromSeconds(Math.Max(1, waitSeconds)));
            var statuses = session.Statuses;
            if (json)
            {
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(
                    statuses.Where(s => s.Presence is not null).Select(s => new
                    {
                        s.Player.Pd, Name = s.Player.DisplayName, s.Presence!.Basic, s.Presence.Game, s.Presence.GameOfferId, s.Presence.ClientType, s.Status,
                    }),
                    CliJson.IndentedEnums));
                return 0;
            }
            var on = statuses.Where(s => s.Online).OrderBy(s => s.Presence!.InGame ? 0 : 1)
                .ThenBy(s => s.Player.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
            Console.WriteLine(on.Count == 0 ? "None of your friends are online." : $"Online ({on.Count} of {session.People.Count}):");
            var where = on.Count == 0 ? new List<FriendLocation>()
                : (await friendLocator.LocateAsync(on, ConsoleReporter.Instance)).ToList();
            foreach (var s in on)
            {
                Console.WriteLine($"  {s.Player.DisplayName,-28} {s.Status}");
                if (where.FirstOrDefault(l => l.Friend.Pd == s.Player.Pd) is { } at)
                    Console.WriteLine($"  {"",-28} on {at.Game.ToUpperInvariant()}: {at.ServerName ?? at.Server}{(at.Password == true ? " (password)" : "")}" +
                                      $"  [{at.Source}]   join: snow friends join {s.Player.DisplayName}");
            }
            return 0;
        }
    }

    private static async Task WaitForFirstReportsAsync(PresenceSession session, IEnumerable<string> pds, TimeSpan atMost)
    {
        var awaited = pds.ToList();
        var allReported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(Snow.Content.Social.Presence.FriendPresence? _)
        {
            if (awaited.TrueForAll(pd => session.Book.Get(pd) is not null)) allReported.TrySetResult();
        }
        session.Book.Changed += Check;
        try
        {
            Check(null);
            await allReported.Task.WaitAsync(atMost, session.Lost);
        }
        catch (TimeoutException) { }
        catch (OperationCanceledException) { }
        finally
        {
            session.Book.Changed -= Check;
        }
    }
}
