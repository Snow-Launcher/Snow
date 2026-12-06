namespace Snow.Core.Platform;

public static class DesktopExec
{
    public static string For(string exePath)
    {
        var quoted = "\"" + exePath + "\"";
        return DotnetRoot() is { } root ? $"env DOTNET_ROOT=\"{root}\" {quoted}" : quoted;
    }

    public static string? DotnetRoot()
    {
        var runtime = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory().TrimEnd('/');
        if (runtime.StartsWith(AppContext.BaseDirectory.TrimEnd('/'), StringComparison.Ordinal)) return null;
        var root = Directory.GetParent(runtime)?.Parent?.Parent?.FullName;
        if (root is null || !File.Exists(Path.Combine(root, "dotnet"))) return null;
        return root is "/usr/share/dotnet" or "/usr/lib/dotnet" or "/usr/lib64/dotnet" ? null : root;
    }
}
