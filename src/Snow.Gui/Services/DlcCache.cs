using System.Text.Json;
using Snow.App;
using Snow.Core.Auth;
using Snow.Core.Game;

namespace Snow.Gui.Services;

public sealed class DlcCache(LibraryService library, AccountStore accounts)
{
    private static readonly string Directory_ = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "dlcs");

    private readonly Dictionary<string, Task<IReadOnlyList<DlcStatus>>> _asked = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public IReadOnlyList<DlcStatus>? Kept(GameProfile profile, string gameDir)
    {
        try
        {
            var file = FileOf(profile);
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<List<DlcStatus>>(File.ReadAllText(file))?
                .Select(d => d with { Installed = d.InstalledNow(gameDir) }).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) { return null; }
    }

    public Task<IReadOnlyList<DlcStatus>> AskAsync(GameProfile profile, string gameDir)
    {
        lock (_gate)
        {
            var key = FileOf(profile);
            if (_asked.TryGetValue(key, out var asked) && !asked.IsFaulted && !asked.IsCanceled) return asked;
            var task = Task.Run(async () =>
            {
                var dlcs = await library.FindDlcsAsync(profile, gameDir).ConfigureAwait(false);
                Keep(key, dlcs);
                return dlcs;
            });
            _asked[key] = task;
            return task;
        }
    }

    private static void Keep(string file, IReadOnlyList<DlcStatus> dlcs)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(dlcs));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }

    private string FileOf(GameProfile profile) => Path.Combine(Directory_, "account-" + (accounts.GetActiveId() ?? "none"), profile.Id + ".json");
}
