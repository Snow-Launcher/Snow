namespace Snow.Core.Game;

public readonly record struct InstallCheck(string RegistryKey, string RegistryValue, string ExecutableName)
{
    public bool IsValid => !string.IsNullOrEmpty(RegistryKey)
        && !string.IsNullOrEmpty(RegistryValue) && !string.IsNullOrEmpty(ExecutableName);
}

public static class InstallCheckOverride
{
    public static InstallCheck Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return default;

        var open = raw.IndexOf('[');
        var close = raw.IndexOf(']');
        if (open < 0 || close <= open) return default;

        var reference = raw.Substring(open + 1, close - open - 1);
        var tail = raw[(close + 1)..].TrimStart('\\', '/');
        if (reference.Length == 0 || tail.Length == 0) return default;

        var firstSep = reference.IndexOf('\\');
        if (firstSep > 0) reference = reference[(firstSep + 1)..];

        var lastSep = reference.LastIndexOf('\\');
        if (lastSep <= 0) return default;
        var key = reference[..lastSep];
        var value = reference[(lastSep + 1)..];

        var exe = tail.Replace('/', '\\').TrimStart('\\');

        return new InstallCheck(key, value, exe);
    }
}
