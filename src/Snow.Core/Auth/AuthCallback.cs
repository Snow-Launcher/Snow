namespace Snow.Core.Auth;

public sealed record AuthCallback(string Code, string State);

public static class AuthCallbackParser
{
    public static AuthCallback? Parse(string requestLine, string expectedPath)
    {
        var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != "GET")
        {
            return null;
        }

        var target = parts[1];
        var separator = target.IndexOf('?');
        var path = separator < 0 ? target : target[..separator];
        if (!string.Equals(path, expectedPath, StringComparison.Ordinal))
        {
            return null;
        }

        var values = separator < 0
            ? new Dictionary<string, string>()
            : ParseQuery(target[(separator + 1)..]);

        if (values.TryGetValue("error", out var error))
        {
            throw new InvalidOperationException($"Sign-in was rejected: {error}");
        }

        if (!values.TryGetValue("code", out var code) || !values.TryGetValue("state", out var state))
        {
            throw new InvalidOperationException("Callback is missing the code or state parameter.");
        }

        return new AuthCallback(code, state);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            result[Uri.UnescapeDataString(kv[0])] = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : string.Empty;
        }

        return result;
    }
}
