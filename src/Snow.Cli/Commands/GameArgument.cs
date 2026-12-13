namespace Snow.Cli;

internal sealed class GameArgument(GameResolver gameResolver, LibraryService library)
{
    internal async Task<(GameProfile? Profile, string Game, string? Dir)> ResolveAsync(string[] args)
    {
        var (game, dir) = CliSupport.ParseGameAndDir(args);
        if (game is null) return await InFolderAsync(Path.GetFullPath(dir!));
        var profile = await gameResolver.ResolveAsync(game, ConsoleReporter.Instance);
        if (profile is null) Console.Error.WriteLine($"Could not resolve '{game}' (sign in, or confirm it's owned).");
        return (profile, game, dir);
    }

    private async Task<(GameProfile? Profile, string Game, string? Dir)> InFolderAsync(string dir)
    {
        try
        {
            if (await library.GameInAsync(dir) is { } found) return (found, found.Id, dir);
            Console.Error.WriteLine($"Snow found none of your games in {dir}. Name the game before the folder, for example: bf4 \"{dir}\"");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException or TaskCanceledException
                                       or Snow.Content.Library.SalGraphQlException or NotSignedInException)
        {
            Console.Error.WriteLine($"Snow couldn't look up which game is in {dir} ({ex.Message}). Name the game before the folder.");
        }
        return (null, "", dir);
    }
}
