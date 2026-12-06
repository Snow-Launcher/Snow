using System.Text.Json;
using Snow.Core.Ea;

namespace Snow.Content.Library;

public sealed class SdkEntitlementsService
{
    private readonly SalGraphQlClient _sal;

    public SdkEntitlementsService(SalGraphQlClient sal) => _sal = sal;

    public async Task<IReadOnlyList<EaEntitlement>> GetAsync(string? groupName, CancellationToken cancellationToken)
    {
        const int pageSize = 100;
        var result = new List<EaEntitlement>();
        for (var page = 1; page <= 50; page++)
        {
            var variables = new
            {
                productIds = Array.Empty<string>(),
                includeChildGroups = false,
                groupNames = string.IsNullOrEmpty(groupName) ? Array.Empty<string>() : new[] { groupName },
                entitlementTag = "",
                pageSize,
                pageNumber = page,
            };

            var data = await _sal.QueryAsync(
                PersistedQueries.SdkEntitlements,
                PersistedQueries.Load(PersistedQueries.SdkEntitlements),
                variables, cancellationToken).ConfigureAwait(false);

            var count = 0;
            if (data.TryGetProperty("me", out var me) &&
                me.TryGetProperty("sdkEntitlements", out var sdk) &&
                sdk.TryGetProperty("entitlements", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in arr.EnumerateArray())
                {
                    count++;
                    result.Add(new EaEntitlement(
                        EntitlementId: Str(e, "id"),
                        EntitlementTag: Str(e, "entitlementTag"),
                        GroupName: Str(e, "groupName"),
                        ItemId: Str(e, "productId"),
                        EntitlementType: Str(e, "entitlementType"),
                        EntitlementSource: "",
                        GrantDate: Str(e, "grantDate"),
                        LastModifiedDate: "",
                        TerminationDate: Str(e, "terminationDate"),
                        UseCount: Int(e, "useCount"),
                        Version: Int(e, "version")));
                }
            }
            if (count < pageSize) break;
        }
        return result;
    }

    private static string Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString() ?? "",
                JsonValueKind.Number => v.TryGetInt64(out var l) ? l.ToString(CultureInfo.InvariantCulture) : v.GetRawText(),
                _ => "",
            }
            : "";

    private static int Int(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : 0;
}
