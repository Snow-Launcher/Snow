using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public sealed class GameMove(IWineEnvironment wine, IMachineRegistry registry, GameUninstall uninstall, GameFolderAccess access)
{
    public static string Destination(GameInstall install, string target)
    {
        var full = Path.GetFullPath(target);
        return Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any()
            ? Path.Combine(full, Path.GetFileName(Path.TrimEndingDirectorySeparator(install.InstallDir)))
            : full;
    }

    public async Task<bool> RunAsync(GameInstall install, string destination, IReporter reporter, CancellationToken cancellationToken = default)
    {
        using var wineScope = wine.ForGame(install.Profile.Id);
        var from = Path.TrimEndingDirectorySeparator(Path.GetFullPath(install.InstallDir));
        var to = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Snow.Core.Battlelog.GameLauncher.IsAnyRunningUnder(from)) { reporter.Warn($"{install.Profile.DisplayName} is running; close it first."); return false; }
        if (string.Equals(from, to, StringComparison.Ordinal)) { reporter.Info("It's already there."); return true; }
        if (to.StartsWith(from + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { reporter.Warn("The new folder can't be inside the old one."); return false; }
        if (Directory.Exists(to) && Directory.EnumerateFileSystemEntries(to).Any()) { reporter.Warn($"{to} exists and isn't empty."); return false; }
        if (!GameUninstall.LooksLikeGameFolder(install)) { reporter.Warn($"{from} doesn't look like the game's own folder; not moving it."); return false; }
        if (!await access.EnsureAsync(install.Profile.DisplayName, from, reporter, cancellationToken).ConfigureAwait(false)) return false;

        var plan = uninstall.Plan(install);
        var oldPath = wine.ToGamePath(from);
        var newPath = wine.ToGamePath(to);

        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        if (Directory.Exists(to)) Directory.Delete(to);
        try
        {
            Directory.Move(from, to);
            reporter.Info($"Moved {install.Profile.DisplayName} to {to}.");
        }
        catch (IOException)
        {
            if (DiskSpace.FreeSpace(to) is long free && plan.Bytes + (512L << 20) > free)
            {
                reporter.Warn($"Not enough space: it needs {DiskSpace.Human(plan.Bytes)}, {DiskSpace.Human(free)} is free there.");
                return false;
            }
            reporter.Info($"Copying {DiskSpace.Human(plan.Bytes)} to {to} ...");
            try
            {
                await Task.Run(() => CopyTree(from, to, cancellationToken), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                reporter.Warn($"Copying failed ({ex.Message}); the game stays where it was.");
                try { Directory.Delete(to, recursive: true); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
                return false;
            }
            Directory.Delete(from, recursive: true);
            reporter.Info($"Moved {install.Profile.DisplayName} to {to}.");
        }

        var rewritten = 0;
        var failed = 0;
        foreach (var key in plan.RegistryKeys)
            foreach (var (path, values) in registry.KeyTree(key))
                foreach (var (name, value) in values)
                    if (Replace(value, oldPath, newPath) is { } updated)
                    {
                        if (registry.SetValue(path, name, updated)) rewritten++;
                        else failed++;
                    }
        reporter.Info(failed == 0
            ? $"Updated {rewritten} registry value(s) to the new folder."
            : $"Updated {rewritten} registry value(s); {failed} couldn't be written (on Windows that needs admin rights).");
        return failed == 0;
    }

    internal static string? Replace(string value, string oldPath, string newPath)
    {
        var at = value.IndexOf(oldPath, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        var end = at + oldPath.Length;
        if (end < value.Length && value[end] is not ('\\' or '/' or '"')) return null;
        return value[..at] + newPath + value[end..];
    }

    private static void CopyTree(string from, string to, CancellationToken cancellationToken)
    {
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: false);
        }
    }
}
