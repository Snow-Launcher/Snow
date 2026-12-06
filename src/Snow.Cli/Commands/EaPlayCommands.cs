namespace Snow.Cli;

internal sealed class EaPlayCommands(EaPlayVault vault)
{
    internal async Task<int> EaPlayCommandAsync(string[] args)
    {
        var words = args.Skip(1).Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        var action = words.Count > 0 ? words[0].ToLowerInvariant() : "list";
        var tier = args.Contains("--pro") ? EaPlayTier.Pro : args.Contains("--standard") ? EaPlayTier.Standard : (EaPlayTier?)null;
        try
        {
            return action switch
            {
                "list" => await ListAsync(args, tier),
                "add" => await AddAsync(string.Join(' ', words.Skip(1)), tier),
                _ => Usage(),
            };
        }
        catch (NotSignedInException ex) { Console.Error.WriteLine(ex.Message); return 1; }
        catch (SalGraphQlException ex) { Console.Error.WriteLine($"EA Play catalog failed: {ex.Message}"); return 1; }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: snow eaplay [list] [--missing] [--pro|--standard] [--json]");
        Console.Error.WriteLine("       snow eaplay add <game|offerId>");
        return 2;
    }

    private async Task<int> ListAsync(string[] args, EaPlayTier? tier)
    {
        var list = await vault.ListAsync(tier);
        var games = args.Contains("--missing") ? list.Games.Where(g => !g.InLibrary).ToList() : list.Games;
        if (args.Contains("--json")) { Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(games, CliJson.Indented)); return 0; }

        var catalog = list.Tier == EaPlayTier.Pro ? "EA Play Pro" : "EA Play";
        Console.WriteLine(list.Membership is { } play ? play.Describe() : "No active EA Play membership: these games need one.");
        Console.WriteLine($"{catalog} games ({games.Count}, {list.Games.Count(g => g.InLibrary)} in your library):");
        foreach (var g in games)
        {
            Console.WriteLine($"  {g.Name}{(g.InLibrary ? "  [in library]" : "")}");
            Console.WriteLine($"      offerId={g.OfferId}  slug={g.Slug}");
        }
        if (games.Any(g => !g.InLibrary)) Console.WriteLine("Add one with: snow eaplay add <game>");
        return 0;
    }

    private async Task<int> AddAsync(string query, EaPlayTier? tier)
    {
        if (query.Length == 0) return Usage();
        var list = await vault.ListAsync(tier);
        var matches = list.Games.Where(g => g.Matches(query)).ToList();
        if (matches.Count == 0) { Console.Error.WriteLine($"No EA Play game matches '{query}'. See: snow eaplay"); return 1; }
        if (matches.Count > 1)
        {
            Console.Error.WriteLine($"'{query}' matches several offers. Pass the offer id:");
            foreach (var m in matches) Console.Error.WriteLine($"  {m.Name,-50} {m.OfferId}");
            return 1;
        }
        var game = matches[0];
        var added = await vault.AddAsync(game);
        if (added.InLibrary)
        {
            Console.WriteLine(added.Outcome == VaultAddOutcome.Added && added.Grant is { OfferIds.Count: > 0 } grant
                ? $"Added {game.Name} to your library ({string.Join(", ", grant.OfferIds)})."
                : added.Describe(game.Name));
            return 0;
        }
        Console.Error.WriteLine(added.Describe(game.Name));
        return 1;
    }
}
