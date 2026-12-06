namespace Snow.App;

public sealed record LaunchProfile(string Name, string Args = "", Dictionary<string, string>? Env = null)
{
    public IReadOnlyDictionary<string, string> Variables => Env ?? new Dictionary<string, string>();
}

public sealed class LaunchProfiles(ISettingsStore settingsStore)
{
    public IReadOnlyList<LaunchProfile> For(string gameId) =>
        settingsStore.Load().LaunchProfiles.GetValueOrDefault(gameId) ?? new List<LaunchProfile>();

    public string? DefaultName(string gameId) => settingsStore.Load().DefaultLaunchProfiles.GetValueOrDefault(gameId);

    public LaunchProfile? Pick(string gameId, string? name, out string? missing)
    {
        missing = null;
        var profiles = For(gameId);
        var wanted = name ?? DefaultName(gameId);
        if (wanted is null) return null;
        var found = profiles.FirstOrDefault(p => string.Equals(p.Name, wanted, StringComparison.OrdinalIgnoreCase));
        if (found is null && name is not null) missing = name;
        return found;
    }

    public void Save(string gameId, LaunchProfile profile) => Change(gameId, list =>
    {
        list.RemoveAll(p => string.Equals(p.Name, profile.Name, StringComparison.OrdinalIgnoreCase));
        list.Add(profile);
    });

    public bool Remove(string gameId, string name)
    {
        var removed = false;
        Change(gameId, list => removed = list.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) > 0);
        var settings = settingsStore.Load();
        if (removed && string.Equals(settings.DefaultLaunchProfiles.GetValueOrDefault(gameId), name, StringComparison.OrdinalIgnoreCase))
            SetDefault(gameId, null);
        return removed;
    }

    public void SetDefault(string gameId, string? name)
    {
        settingsStore.Update(settings =>
        {
            var defaults = new Dictionary<string, string>(settings.DefaultLaunchProfiles, StringComparer.OrdinalIgnoreCase);
            if (name is null) defaults.Remove(gameId); else defaults[gameId] = name;
            return settings with { DefaultLaunchProfiles = defaults };
        });
    }

    private void Change(string gameId, Action<List<LaunchProfile>> change)
    {
        settingsStore.Update(settings =>
        {
            var all = new Dictionary<string, List<LaunchProfile>>(settings.LaunchProfiles, StringComparer.OrdinalIgnoreCase);
            var list = all.TryGetValue(gameId, out var existing) ? new List<LaunchProfile>(existing) : new List<LaunchProfile>();
            change(list);
            if (list.Count == 0) all.Remove(gameId); else all[gameId] = list;
            return settings with { LaunchProfiles = all };
        });
    }

    public static (string Key, string Value)? ParseVariable(string text) =>
        text.IndexOf('=') is > 0 and var at ? (text[..at].Trim(), text[(at + 1)..]) : null;
}
