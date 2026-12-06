namespace Snow.Core.Game;

public sealed record GameProfile(
    string Id,
    string DisplayName,
    string ExecutableName,
    string RegistryKey,
    string RegistryKeyFallback,
    string RegistryValue,
    string ContentId,
    string PipeName,
    string ProcessName)
{
    public string BattlelogTag { get; init; } = "";

    public int MasterTitleId { get; init; }

    public string GameSlug { get; init; } = "";

    public string OfferId { get; init; } = "";

    public string InstallFolder { get; init; } = "";

    public string ExecutePathOverride { get; init; } = "";
}

public sealed record GameInstall(GameProfile Profile, string InstallDir, string ExecutablePath)
{
    public string LaunchParameters { get; init; } = "";

    public bool ExecuteElevated { get; init; }

    public bool UpdateUnfinished { get; init; }

    public bool NeedsSetup { get; init; }
}
