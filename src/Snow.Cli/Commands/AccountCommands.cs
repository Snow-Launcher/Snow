namespace Snow.Cli;

internal sealed class AccountCommands(AccountStore store, AccountSignIn signIn, SnowSession session)
{
    internal async Task<int> AccountCommandAsync(string[] args)
    {
        var sub = args.Length > 1 ? args[1] : "list";
        switch (sub)
        {
            case "list":
            {
                var accounts = await store.ListAsync(CancellationToken.None);
                foreach (var problem in store.Problems) Console.Error.WriteLine(problem);
                if (accounts.Count == 0) { Console.WriteLine("No accounts. Run: snow login"); return 0; }
                foreach (var a in accounts)
                {
                    var marker = a.IsActive ? "*" : " ";
                    if (a.ReadError is { } readError) { Console.WriteLine($"{marker} {a.Id}  [unreadable: {readError}]"); continue; }
                    var name = a.DisplayName ?? "(name unknown - run: snow whoami)";
                    var token = a.TokenValid ? "valid" : "expired";
                    Console.WriteLine($"{marker} {a.Id}  {name}  [{token}]");
                }
                return 0;
            }

            case "use":
                if (args.Length < 3) { Console.Error.WriteLine("Usage: snow accounts use <id>"); return 2; }
                store.SetActiveId(args[2]);
                Console.WriteLine($"Active account is now {args[2]}.");
                return 0;

            case "add":
            {
                var id = args.Length > 2 ? args[2] : store.NextFreeSlot();
                return await LoginAsync(id, makeActive: true);
            }

            case "remove":
                if (args.Length < 3) { Console.Error.WriteLine("Usage: snow accounts remove <id>"); return 2; }
                store.Delete(args[2]);
                Console.WriteLine($"Removed account {args[2]}.");
                return 0;

            default:
                Console.Error.WriteLine("Usage: snow accounts [list | use <id> | add [id] | remove <id>]");
                return 2;
        }
    }

    internal async Task<int> LoginAsync(string id, bool makeActive)
    {
        var exePath = Environment.ProcessPath!;
        if (exePath.EndsWith("dotnet", StringComparison.OrdinalIgnoreCase) ||
            exePath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine(
                "Warning: run the built Snow.Cli executable (not 'dotnet run') so the qrc:// " +
                "login handler points at the app. Sign-in will not complete otherwise.");
        }
        SignInResult result;
        try
        {
            result = await signIn.SignInAsync(id, makeActive, url =>
            {
                Console.WriteLine("Opening your browser to sign in...");
                CliSupport.OpenBrowserOrPrint(url);
            }, ConsoleReporter.Instance, CancellationToken.None);
        }
        catch (InvalidOperationException ex) { Console.Error.WriteLine($"Error: {ex.Message}"); return 1; }

        var account = result.Account;
        var label = account.DisplayName is null ? "" : $" ({account.DisplayName})";
        Console.WriteLine(result.WasKnown && account.Id != id
            ? $"That account{label} was already added as {account.Id}; refreshed its login{(makeActive ? " and made it active" : "")}."
            : $"Signed in. Account {account.Id}{label} stored.");
        return 0;
    }

    internal async Task<int> WhoAmIAsync()
    {
        var accessToken = await session.GetAccessTokenAsync();
        if (accessToken is null)
        {
            Console.Error.WriteLine("Not signed in. Run: snow login");
            return 1;
        }

        using var battlelog = await Snow.Core.Battlelog.BattlelogSession.CreateAsync(
            accessToken, CancellationToken.None);
        Console.WriteLine($"Battlelog session established.");
        Console.WriteLine($"  Soldier: {battlelog.PersonaName ?? "(unknown)"}");
        Console.WriteLine($"  Persona id: {battlelog.PersonaId}");

        var active = await store.GetActiveAsync(CancellationToken.None);
        if (active is not null && (active.DisplayName != battlelog.PersonaName || active.PersonaId != battlelog.PersonaId))
        {
            await store.SaveAsync(
                active with { DisplayName = battlelog.PersonaName, PersonaId = battlelog.PersonaId }, CancellationToken.None);
        }
        return 0;
    }

    internal int Logout()
    {
        var active = store.GetActiveId();
        if (active is null) { Console.WriteLine("Not signed in."); return 0; }
        store.Delete(active);
        Console.WriteLine($"Signed out account {active}. Removed.");
        return 0;
    }

    internal async Task<int> StatusAsync()
    {
        var account = await store.GetActiveAsync(CancellationToken.None);
        if (account is null)
        {
            Console.WriteLine("Not signed in. Run: snow login");
        }
        else
        {
            var state = account.Tokens.IsExpired(TimeSpan.Zero) ? "expired (refresh needed)" : "valid";
            var name = account.DisplayName is null ? "" : $" ({account.DisplayName})";
            Console.WriteLine($"Signed in. Active account {account.Id}{name}. Access token {state}, expires {account.Tokens.ExpiresAtUtc:u}.");
        }
        return 0;
    }

    internal async Task<int> DebugPersonasAsync()
    {
        var at = await session.GetAccessTokenAsync();
        if (at is null) { Console.Error.WriteLine("Not signed in. Run: snow login"); return 1; }
        Console.WriteLine(await BattlelogSession.FetchPersonasRawAsync(at, CancellationToken.None));
        return 0;
    }

    internal Task<int> LoginActiveAsync() =>
        LoginAsync(store.GetActiveId() ?? store.NextFreeSlot(), makeActive: true);
}
