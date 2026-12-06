using System.Text.Json;
using Snow.Core.Game;

namespace Snow.Content.Library;

public sealed record GameCatalogEntry(
    string OfferId,
    string ContentId,
    int MasterTitleId,
    string DisplayName,
    string RegistryKey,
    string RegistryValue,
    string ExecutableName,
    string InstallationDirectory,
    string ExecuteParameters,
    string ExecutePathOverride = "");

public sealed class GameCatalog
{
    private readonly ContentService _content;

    public GameCatalog(ContentService content) => _content = content;

    public async Task<GameCatalogEntry?> ResolveAsync(string offerId, CancellationToken cancellationToken)
    {
        var arr = await _content.GetLegacyCatalogRawAsync(new[] { offerId }, null, cancellationToken)
            .ConfigureAwait(false);
        if (arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0) return null;

        var o = arr[0];
        var check = InstallCheckOverride.Parse(Str(o, "installCheckOverride"));
        return new GameCatalogEntry(
            OfferId: Str(o, "offerId") ?? offerId,
            ContentId: Str(o, "contentId") ?? "",
            MasterTitleId: int.TryParse(Str(o, "primaryMasterTitleId"), out var m) ? m : 0,
            DisplayName: Str(o, "displayName") ?? "",
            RegistryKey: check.RegistryKey,
            RegistryValue: check.RegistryValue,
            ExecutableName: check.ExecutableName,
            InstallationDirectory: Str(o, "installationDirectory") ?? "",
            ExecuteParameters: Str(o, "executeParameters") ?? "",
            ExecutePathOverride: Str(o, "executePathOverride") ?? "");
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
