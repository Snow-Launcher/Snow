#pragma warning disable CA5351
using System.Security.Cryptography;
using Snow.Core.Game;

namespace Snow.App;

internal sealed record ComparedSave(CloudSaveEntry Entry, string? Local, CloudSaveFile? Cloud);

internal sealed class CloudSaveComparer(SaveRoots roots)
{
    public List<ComparedSave> Compare(CloudSaveRules rules, IReadOnlyList<CloudSaveFile> cloud, IReadOnlyDictionary<string, string> lastSync)
    {
        var paths = new Dictionary<string, (string? File, CloudSaveFile? Cloud)>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in cloud) paths[f.Path] = (roots.ToHost(f.Path), f);
        foreach (var (path, file) in LocalFiles(rules))
            paths[path] = (file, paths.TryGetValue(path, out var known) ? known.Cloud : null);

        var result = new List<ComparedSave>();
        foreach (var (path, (file, c)) in paths.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            var exists = file is not null && File.Exists(file);
            var md5 = exists ? Md5Of(file!) : null;
            DateTimeOffset? time = exists ? File.GetLastWriteTimeUtc(file!) : null;
            var (winner, conflict) = CloudSaveSync.Decide(md5, time, c?.Md5, c?.LastModified, lastSync.GetValueOrDefault(path));
            result.Add(new ComparedSave(new CloudSaveEntry(path, file, exists ? new FileInfo(file!).Length : null, time, c?.Size, c?.LastModified, winner, conflict), md5, c));
        }
        return result;
    }

    private IEnumerable<(string Path, string File)> LocalFiles(CloudSaveRules rules)
    {
        foreach (var folder in rules.SearchFolders())
        {
            if (roots.ToHost(folder) is not { } dir || !Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                if (roots.ToCloud(file) is { } path && rules.Covers(path)) yield return (path, file);
        }
    }

    private static string Md5Of(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToBase64String(MD5.HashData(stream));
    }
}
