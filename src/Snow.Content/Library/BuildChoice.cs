namespace Snow.Content.Library;

public static class BuildChoice
{
    public const string Live = "live";

    public static IReadOnlyList<GameBuild> Find(IReadOnlyList<GameBuild> builds, string wanted)
    {
        if (wanted.Equals(Live, StringComparison.OrdinalIgnoreCase)) return builds.FirstOrDefault(b => b.IsLive) is { } live ? [live] : builds.Take(1).ToList();
        if (builds.FirstOrDefault(b => b.BuildId.Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { } exact) return [exact];
        var versions = builds.Where(b => b.GameVersion == wanted).ToList();
        return (versions.Count > 0 ? versions : builds.Where(b => b.BuildId.Contains(wanted, StringComparison.OrdinalIgnoreCase))).DistinctBy(ShortId).ToList();
    }

    public static string ShortId(GameBuild build) => build.BuildId[(build.BuildId.LastIndexOf('/') + 1)..];
}
