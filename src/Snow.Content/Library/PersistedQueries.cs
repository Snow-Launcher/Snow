using System.Collections.Concurrent;
using System.Reflection;

namespace Snow.Content.Library;

public static class PersistedQueries
{
    public const string GetPreloadedOwnedGames = "getPreloadedOwnedGames";
    public const string GetLegacyCatalogDefs = "getLegacyCatalogDefs";
    public const string AvailableBuilds = "availableBuilds";
    public const string DownloadUrl = "downloadUrl";
    public const string SdkEntitlements = "sdkEntitlements";
    public const string GameImages = "GameImages";

    private static readonly ConcurrentDictionary<string, string> Cache = new();
    private static readonly Assembly Asm = typeof(PersistedQueries).Assembly;

    public static string Load(string operationName) => Cache.GetOrAdd(operationName, name =>
    {
        var suffix = ".Graphql." + name + ".gql";
        var resource = Asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(suffix, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Embedded query '{name}' not found.");
        using var stream = Asm.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });
}
