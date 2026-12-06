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

    public bool IsVault => OwnershipMethods.Count > 0 && OwnershipMethods.All(m => m == VaultMethod);

    public bool IsEntitled => Status is null || Status.Equals("ACTIVE", StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<OwnedGame> OwnedFirst(IEnumerable<OwnedGame> games) => games.OrderBy(g => g.IsVault ? 1 : 0).ToList();
}

public sealed record GameBuild(string BuildId, string? DownloadType, string? GameVersion, string? BuildLiveDate)
{
    public bool IsLive => string.Equals(DownloadType, "LIVE", StringComparison.OrdinalIgnoreCase);
}

public sealed record DownloadLocation(string Url, string? SyncUrl);

public sealed record LegacyOffer(
    string OfferId,
    string? ContentId,
    string? PrimaryMasterTitleId,
    string? DisplayName,
    string? DisplayType,
    string? ExecutePathOverride,
    string? InstallationDirectory,
    string? InstallCheckOverride,
    string? DipManifestRelativePath,
    string? SoftwarePlatform,
    bool IsDownloadable,
    IReadOnlyList<LegacyDownload> Downloads);

public sealed record LegacyDownload(
    string? DownloadType,
    string? Version,
    string? GameVersion,
    string? BuildReleaseVersion,
    string? BuildLiveDate);
