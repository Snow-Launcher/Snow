using System.Text.Json;

namespace Snow.Content;

internal static class JsonFields
{
    internal static string? Str(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    internal static IEnumerable<JsonElement> Items(JsonElement parent) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray()
            : Enumerable.Empty<JsonElement>();
}
