using System.Diagnostics;

namespace Snow.Core.Platform;

public interface IWineEnvironment
{
    bool IsNeeded { get; }

    string Prefix { get; }

    string GeneralPrefix { get; }

    IReadOnlyList<string> OtherPrefixes => [];

    IReadOnlyList<OtherLauncherGame> OtherLauncherGames => [];

    string DriveC { get; }

    string? GamesRoot => null;

    WineRunner Runner { get; }

    bool PrefixExists { get; }

    bool Is64BitPrefix { get; }

    bool EnsurePrefix();

    ProcessStartInfo StartInfo(string exePath, string commandLine, string workingDirectory);

    IDisposable ForGame(string? gameId);

    string LocalAppData();

    string ToWindowsPath(string hostPath);

    string? ToHostPath(string windowsPath);

    string ToGamePath(string hostPath) => IsNeeded ? ToWindowsPath(hostPath) : hostPath;

    string? FromGamePath(string gamePath) => IsNeeded ? ToHostPath(gamePath) : gamePath;
}

public sealed class WineEnvironment : IWineEnvironment
{
    public bool IsNeeded => Wine.IsNeeded;
    public string Prefix => Wine.Prefix;
    public string GeneralPrefix => WineConfig.Load().Prefix;
    public IReadOnlyList<string> OtherPrefixes =>
        WineConfig.Load().KnownPrefixes().Where(p => p != Path.TrimEndingDirectorySeparator(Wine.Prefix)).ToList();
    public IReadOnlyList<OtherLauncherGame> OtherLauncherGames =>
        OperatingSystem.IsWindows() ? [] : OtherLaunchers.Find(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    public string DriveC => Wine.DriveC;
    public string? GamesRoot => GamesLayout.Current.GamesDir;
    public WineRunner Runner => Wine.Config.Runner;
    public bool PrefixExists => Wine.PrefixExists;
    public bool Is64BitPrefix => Wine.Is64BitPrefix;
    public bool EnsurePrefix() => Wine.EnsurePrefix();
    public ProcessStartInfo StartInfo(string exePath, string commandLine, string workingDirectory) =>
        Wine.StartInfo(exePath, commandLine, workingDirectory);
    public IDisposable ForGame(string? gameId) => Wine.ForGame(gameId);
    public string LocalAppData() => Wine.LocalAppData();
    public string ToWindowsPath(string hostPath) => Wine.ToWindowsPath(hostPath);
    public string? ToHostPath(string windowsPath) => Wine.ToHostPath(windowsPath);
}
