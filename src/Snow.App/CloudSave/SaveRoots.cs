using Snow.Core.Platform;

namespace Snow.App;

public sealed class SaveRoots(IWineEnvironment wine)
{
    public IReadOnlyDictionary<string, string> All()
    {
        var roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (wine.IsNeeded)
        {
            var user = Path.GetDirectoryName(Path.GetDirectoryName(wine.LocalAppData().TrimEnd('/')))!;
            roots["Documents"] = Path.Combine(user, "Documents");
            roots["SavedGames"] = Path.Combine(user, "Saved Games");
            roots["AppData"] = Path.Combine(user, "AppData", "Roaming");
            roots["LocalAppData"] = Path.Combine(user, "AppData", "Local");
            roots["ProgramData"] = Path.Combine(wine.DriveC, "ProgramData");
            roots["UserProfile"] = user;
        }
        else
        {
            var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            roots["Documents"] = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            roots["SavedGames"] = Path.Combine(user, "Saved Games");
            roots["AppData"] = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            roots["LocalAppData"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            roots["ProgramData"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            roots["UserProfile"] = user;
        }
        return roots;
    }

    public string? ToHost(string cloudPath)
    {
        if (!cloudPath.StartsWith('%') || cloudPath.IndexOf('%', 1) is not (> 1 and var end)) return null;
        if (!All().TryGetValue(cloudPath[1..end], out var root)) return null;
        var rest = cloudPath[(end + 1)..].TrimStart('/', '\\');
        return rest.Length == 0 ? root : Path.Combine(root, rest.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar));
    }

    public string? ToCloud(string file)
    {
        var full = Path.GetFullPath(file);
        foreach (var (name, root) in All().OrderByDescending(r => r.Value.Length))
        {
            var r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (full.StartsWith(r + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                return $"%{name}%/" + full[(r.Length + 1)..].Replace(Path.DirectorySeparatorChar, '/');
        }
        return null;
    }
}
