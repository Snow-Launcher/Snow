namespace Snow.App;

internal static class HelperOutput
{
    public static bool IsOwn(string? line) =>
        line is { Length: > 0 } && (line.StartsWith("snow-", StringComparison.Ordinal) || line.StartsWith("usage: snow-", StringComparison.Ordinal));
}
