namespace Snow.Content.Library;

public sealed record OwnedGame(
    string OfferId,
    string Name,
    bool Downloadable,
    string? GameType,
    string? BaseTitle,
    string? GameSlug,
    string? Status,
    IReadOnlyList<string> OwnershipMethods)
{
    public const string VaultMethod = "VAULT";
    public const string PlayFirstTrial = "PLAY_FIRST_TRIAL";

    public string? StoreSlug { get; init; }

    public string? TileSlug => StoreSlug ?? GameSlug;

    public string? TrialType { get; init; }

    public bool IsEaPlayTrial => TrialType == PlayFirstTrial;

    public bool IsVault => OwnershipMethods.Count > 0 && OwnershipMethods.All(m => m == VaultMethod);

    public bool IsBought => !IsVault && StoreSlug is null;

    public bool IsEntitled => Status is null || Status.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase);

    public int Precedence => IsEaPlayTrial ? 2 : IsVault ? 1 : 0;

    public static IReadOnlyList<OwnedGame> OwnedFirst(IEnumerable<OwnedGame> games) => games.OrderBy(g => g.Precedence).ToList();
}

public sealed record GameBuild(string BuildId, string? DownloadType, string? GameVersion, string? BuildLiveDate)
{
    public bool IsLive => string.Equals(DownloadType, "LIVE", StringComparison.OrdinalIgnoreCase);
}

public sealed record DownloadLocation(string Url, string? SyncUrl);

