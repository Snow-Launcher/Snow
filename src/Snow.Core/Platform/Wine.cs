using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Snow.Core.Platform;

public static class Wine
{
    public static bool IsNeeded => !OperatingSystem.IsWindows();

    private sealed record CachedConfig(WineConfig Config, DateTime Written);

    private static volatile CachedConfig? _cached;
    private static readonly AsyncLocal<WineConfig?> Scoped = new();

    public static WineConfig Config => Scoped.Value ?? General;

    private static WineConfig General
    {
        get
        {
            var written = Written();
            var cached = _cached;
            if (cached is null || cached.Written != written)
            {
                cached = new CachedConfig(WineConfig.Load(), written);
                _cached = cached;
            }
            return cached.Config;
        }
    }

    private static DateTime Written()
    {
        try { return File.GetLastWriteTimeUtc(WineConfig.FilePath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
    }

    public static IDisposable ForGame(string? gameId)
    {
        var general = General;
        var game = general.ForGame(gameId);
        if (ReferenceEquals(game, general)) return NoScope.Instance;
        var before = Scoped.Value;
        Scoped.Value = game;
        return new Scope(before);
    }

    public static IDisposable Use(WineConfig config)
    {
        var before = Scoped.Value;
        Scoped.Value = config;
        return new Scope(before);
    }

    public static void Reload() => _cached = null;

    private sealed class Scope(WineConfig? before) : IDisposable
    {
        public void Dispose() => Scoped.Value = before;
    }

    private sealed class NoScope : IDisposable
    {
        public static readonly NoScope Instance = new();
        public void Dispose() { }
    }

    public static string Prefix => Config.Prefix;
    public static string DriveC => Path.Combine(Prefix, "drive_c");
    private static string DosDevices => Path.Combine(Prefix, "dosdevices");

    public static ProcessStartInfo StartInfo(string exePath, string commandLine, string workingDirectory)
    {
        var config = Config;
        var (fileName, leadingArgs) = config.Runner switch
        {
            WineRunner.Proton => (ProtonScript(config), "run "),
            WineRunner.Umu => (UmuExecutable(), ""),
            _ => (WineBinary(config), ""),
        };

        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = $"{leadingArgs}\"{exePath}\" {commandLine}".TrimEnd(),
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
        };
        ApplyEnvironment(startInfo, config, forTool: false);
        return startInfo;
    }

    public static ProcessStartInfo StartInfo(string exePath, IEnumerable<string> arguments, string workingDirectory)
    {
        var startInfo = StartInfo(exePath, "", workingDirectory);
        var leading = WindowsCommandLine.Split(startInfo.Arguments);
        startInfo.Arguments = "";
        foreach (var argument in leading.Concat(arguments)) startInfo.ArgumentList.Add(argument);
        return startInfo;
    }

    public static Process? StartQuietly(ProcessStartInfo startInfo, Action<string>? line = null)
    {
        startInfo.UseShellExecute = false;
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        var process = Process.Start(startInfo);
        if (process is null) return null;
        process.OutputDataReceived += (_, e) => { if (e.Data is { } text) line?.Invoke(text); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is { } text) line?.Invoke(text); };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    public static WineToolRun RunTool(string program, IEnumerable<string> arguments, TimeSpan? timeout = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var config = Config;
        var viaUmu = config.Runner == WineRunner.Umu;
        var startInfo = new ProcessStartInfo
        {
            FileName = viaUmu ? Umu.Executable ?? "umu-run" : ToolWine(config),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.Latin1,
        };
        startInfo.ArgumentList.Add(program);
        foreach (var a in arguments) startInfo.ArgumentList.Add(a);
        ApplyEnvironment(startInfo, config, forTool: !viaUmu);
        if (viaUmu && program != "wineboot") startInfo.Environment["PROTON_VERB"] = "runinprefix";
        foreach (var (key, value) in environment ?? new Dictionary<string, string>()) startInfo.Environment[key] = value;
        var command = startInfo.FileName + " " + string.Join(' ', startInfo.ArgumentList);

        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return WineToolRun.NotStarted(command, ex.Message);
        }
        if (process is null) return WineToolRun.NotStarted(command, "no process was started");

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            var limit = timeout ?? TimeSpan.FromSeconds(60);
            if (!process.WaitForExit(limit))
            {
                try { process.Kill(); } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
                return new WineToolRun(command, WineToolOutcome.TimedOut, -1, "", $"{command} did not finish within {limit.TotalSeconds:0} s");
            }
            return new WineToolRun(command, WineToolOutcome.Exited, process.ExitCode, stdout.GetAwaiter().GetResult(), null);
        }
    }

    private const string WmicMarker = "@@SNOW@@";

    public static (List<List<Dictionary<string, string>>> Tables, uint VolumeSerial) WmicAll(IReadOnlyList<(string WmiClass, string[] Properties)> queries)
    {
        var arguments = new List<string> { "/c" };
        foreach (var (wmiClass, properties) in queries)
            arguments.AddRange(["wmic", "path", wmiClass, "get", string.Join(",", properties), "&", "echo", WmicMarker, "&"]);
        arguments.AddRange(VolArgs[1..]);
        var result = RunTool("cmd", arguments, environment: new Dictionary<string, string> { ["WINEDLLOVERRIDES"] = "dxgi=b;winedbg.exe=d" });
        return ParseWmicAll(result.Outcome == WineToolOutcome.Exited ? result.Output : "", queries.Count);
    }

    public static (List<List<Dictionary<string, string>>> Tables, uint VolumeSerial) ParseWmicAll(string output, int queries)
    {
        var parts = output.Replace("\r", "").Split(WmicMarker);
        var tables = Enumerable.Range(0, queries).Select(i => i < parts.Length - 1 ? ParseWmicTable(parts[i]) : new()).ToList();
        var volume = parts.Length == queries + 1 ? ParseVolumeSerial(parts[^1]) : 0;
        return (tables, volume);
    }

    private static uint ParseVolumeSerial(string output) =>
        Regex.Match(output, @"\b([0-9A-Fa-f]{4})-([0-9A-Fa-f]{4})\b") is { Success: true } m ? Convert.ToUInt32(m.Groups[1].Value + m.Groups[2].Value, 16) : 0;

    public static List<Dictionary<string, string>> ParseWmicTable(string output)
    {
        var rows = new List<Dictionary<string, string>>();
        var lines = output.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count == 0) return rows;

        var header = lines[0];
        var columns = Regex.Matches(header, @"\S+").Select(m => (Name: m.Value, Start: m.Index)).ToList();
        foreach (var line in lines.Skip(1))
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < columns.Count; i++)
            {
                var start = columns[i].Start;
                if (start >= line.Length) { row[columns[i].Name] = ""; continue; }
                var end = i + 1 < columns.Count ? Math.Min(columns[i + 1].Start, line.Length) : line.Length;
                row[columns[i].Name] = line[start..end].Trim();
            }
            rows.Add(row);
        }
        return rows;
    }

    private static readonly string[] VolArgs = { "/c", "vol", "c:" };
    private static readonly string[] WinebootInitArgs = { "-i" };

    public static bool RegAdd(string key, string name, string value, string hive = "HKLM") =>
        RunTool("reg", new[] { "add", hive + "\\" + key, "/v", name, "/t", "REG_SZ", "/d", value, "/f", "/reg:64" })
            .Succeeded;

    public static bool PrefixExists => File.Exists(Path.Combine(Prefix, "system.reg"));

    public static string LocalAppData()
    {
        try
        {
            foreach (var line in File.ReadLines(Path.Combine(Prefix, "user.reg")))
            {
                const string key = "\"Local AppData\"=\"";
                if (!line.StartsWith(key, StringComparison.Ordinal)) continue;
                var value = line[key.Length..].TrimEnd('"').Replace(@"\\", @"\", StringComparison.Ordinal);
                if (ToHostPath(value) is { } host) return host;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return DefaultLocalAppData(Config.Runner);
    }

    public static string PrefixUser(WineRunner runner) => runner == WineRunner.Wine ? Environment.UserName : "steamuser";

    public static string DefaultLocalAppData(WineRunner runner) => Path.Combine(DriveC, "users", PrefixUser(runner), "AppData", "Local");

    public static bool Is64BitPrefix => !PrefixExists || Directory.Exists(Path.Combine(DriveC, "windows", "syswow64"));

    private const string ResProtocolKey = @"[Software\\Classes\\PROTOCOLS\\Handler\\res]";

    public static bool HasResProtocol(string systemReg) =>
        File.Exists(systemReg) && File.ReadLines(systemReg).Any(line => line.StartsWith(ResProtocolKey, StringComparison.Ordinal));

    public static void EnsureResProtocol()
    {
        if (Config.Runner != WineRunner.Wine || !PrefixExists || HasResProtocol(Path.Combine(Prefix, "system.reg"))) return;
        RunTool("regsvr32", ["/s", "mshtml.dll"], TimeSpan.FromMinutes(1), new Dictionary<string, string> { ["WINEDLLOVERRIDES"] = "mscoree=" });
    }

    public static string? PrefixProblem { get; private set; }

    public static bool EnsurePrefix()
    {
        PrefixProblem = null;
        if (PrefixExists) return true;
        Directory.CreateDirectory(Path.GetDirectoryName(Prefix.TrimEnd('/'))!);
        var noMonoGecko = new Dictionary<string, string> { ["WINEDLLOVERRIDES"] = "mscoree,mshtml=" };

        if (Config.Runner == WineRunner.Wine)
        {
            RunTool("wineboot", WinebootInitArgs, TimeSpan.FromMinutes(5), noMonoGecko);
            if (PrefixExists) EnsureResProtocol();
        }
        else
        {
            var startInfo = StartInfo("wineboot", "-i", Environment.CurrentDirectory);
            foreach (var (key, value) in noMonoGecko) startInfo.Environment[key] = value;
            var said = new System.Collections.Concurrent.ConcurrentQueue<string>();
            try
            {
                using var process = StartQuietly(startInfo, said.Enqueue);
                process?.WaitForExit(TimeSpan.FromMinutes(5));
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            PrefixProblem = UmuProblem(said);
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(60);
        while (!PrefixExists && DateTime.UtcNow < deadline && Directory.Exists(DriveC)) Thread.Sleep(500);
        if (PrefixExists) PrefixProblem = null;
        return PrefixExists;
    }

    public static string? UmuProblem(IEnumerable<string> output)
    {
        var lines = output.ToList();
        if (lines.Any(l => l.Contains("network error", StringComparison.OrdinalIgnoreCase)) ||
            lines.Any(l => l.Contains("not found in", StringComparison.Ordinal) && l.Contains("compatibilitytools.d", StringComparison.Ordinal)))
            return "umu couldn't download GE-Proton (a network error, or GitHub's limit of 60 lookups per hour on this connection). Try again in a while.";
        return lines.FirstOrDefault(l => l.StartsWith("ERROR:", StringComparison.Ordinal))?["ERROR:".Length..].Trim();
    }

    public static bool RegDeleteIfPresent(string machineKey, string name) =>
        RunTool("reg", new[] { "delete", @"HKLM\" + machineKey, "/v", name, "/f", "/reg:64" }).Outcome == WineToolOutcome.Exited;

    public static bool RegDeleteKey(string machineKey) =>
        RunTool("reg", new[] { "delete", @"HKLM\" + machineKey, "/f", "/reg:64" }).Succeeded;

    public static string? RegQuery(string machineKey, string name)
    {
        if (RunTool("reg", new[] { "query", @"HKLM\" + machineKey, "/v", name, "/reg:64" }) is not { Succeeded: true } result) return null;
        foreach (var line in result.Output.Split('\n'))
        {
            var at = line.IndexOf("REG_SZ", StringComparison.Ordinal);
            if (at < 0 || !line.TrimStart().StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
            return line[(at + "REG_SZ".Length)..].Trim();
        }
        return null;
    }

    public static bool RegKeyExists(string machineKey) =>
        RunTool("reg", new[] { "query", @"HKLM\" + machineKey, "/reg:64" }).Succeeded;

    public static bool RegDelete(string machineKey, string name) =>
        RunTool("reg", new[] { "delete", @"HKLM\" + machineKey, "/v", name, "/f", "/reg:64" }).Succeeded;

    public static string ToWindowsPath(string hostPath)
    {
        var full = Path.GetFullPath(hostPath);
        string? bestLetter = null;
        var bestRoot = "";
        foreach (var (letter, root) in Drives())
        {
            var rootSlash = root.TrimEnd('/') + "/";
            if ((full == root || full.StartsWith(rootSlash, StringComparison.Ordinal)) && root.Length > bestRoot.Length)
            {
                bestLetter = letter;
                bestRoot = root;
            }
        }
        if (bestLetter is null) return "Z:" + full.Replace('/', '\\');
        var rest = full.Length > bestRoot.Length ? full[bestRoot.Length..].TrimStart('/') : "";
        return $"{bestLetter}:\\{rest.Replace('/', '\\')}";
    }

    public static string? ToHostPath(string windowsPath)
    {
        if (windowsPath.StartsWith('/')) return windowsPath;
        if (windowsPath.Length < 2 || windowsPath[1] != ':' || !char.IsLetter(windowsPath[0])) return null;

        var letter = char.ToUpperInvariant(windowsPath[0]).ToString();
        var root = Drives().FirstOrDefault(d => d.Letter == letter).Root;
        if (root is null) return null;
        var rest = windowsPath[2..].Replace('\\', '/').Trim('/');
        return HostPath.ResolveCase(rest.Length == 0 ? root : Path.Combine(root, rest));
    }

    private static IEnumerable<(string Letter, string Root)> Drives()
    {
        if (!Directory.Exists(DosDevices)) yield break;
        foreach (var link in Directory.EnumerateFileSystemEntries(DosDevices))
        {
            var name = Path.GetFileName(link);
            if (name.Length != 2 || name[1] != ':' || !char.IsLetter(name[0])) continue;
            string? root;
            try { root = new DirectoryInfo(link).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? link; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (Directory.Exists(root)) yield return (char.ToUpperInvariant(name[0]).ToString(), Path.GetFullPath(root));
        }
    }

    private static void ApplyEnvironment(ProcessStartInfo startInfo, WineConfig config, bool forTool)
    {
        startInfo.Environment["WINEDEBUG"] = Environment.GetEnvironmentVariable("WINEDEBUG") ?? "-all";
        startInfo.Environment["DXVK_LOG_LEVEL"] = Environment.GetEnvironmentVariable("DXVK_LOG_LEVEL") ?? "warn";
        startInfo.Environment["WINEPREFIX"] = config.Prefix;
        if (forTool) return;

        switch (config.Runner)
        {
            case WineRunner.Proton:
                LinkProtonPrefix(config.Prefix);
                startInfo.Environment["STEAM_COMPAT_DATA_PATH"] = CompatDataPath(config.Prefix);
                startInfo.Environment["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = SteamRoot() ?? CompatDataPath(config.Prefix);
                break;
            case WineRunner.Umu:
                startInfo.Environment["PROTONPATH"] = string.IsNullOrEmpty(config.Proton) ? Umu.GeProton : config.Proton;
                if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GAMEID"))) startInfo.Environment["GAMEID"] = "0";
                break;
        }
    }

    public static void LinkProtonPrefix(string prefix)
    {
        var dir = prefix.TrimEnd('/');
        if (Path.GetFileName(dir) == "pfx") return;
        var link = Path.Combine(dir, "pfx");
        if (Directory.Exists(link) || File.Exists(link) || new FileInfo(link).LinkTarget is not null) return;
        try
        {
            Directory.CreateDirectory(dir);
            File.CreateSymbolicLink(link, ".");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string CompatDataPath(string prefix) =>
        Path.GetFileName(prefix.TrimEnd('/')) == "pfx" ? Path.GetDirectoryName(prefix.TrimEnd('/'))! : prefix;

    private static string UmuExecutable() => Umu.Executable
        ?? throw new InvalidOperationException("umu-launcher isn't installed yet. Run: snow setup <game>   (Snow installs it)");

    private static string WineBinary(WineConfig config) => string.IsNullOrWhiteSpace(config.Wine) ? "wine" : config.Wine;

    private static string ProtonScript(WineConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.Proton))
            throw new InvalidOperationException("Runner is proton but no Proton directory is set. Run: snow wine set proton <dir>");
        return File.Exists(config.Proton) ? config.Proton : Path.Combine(config.Proton, "proton");
    }

    private static string ToolWine(WineConfig config)
    {
        if (config.Runner != WineRunner.Wine && !string.IsNullOrWhiteSpace(config.Proton))
        {
            var dir = File.Exists(config.Proton) ? Path.GetDirectoryName(config.Proton)! : config.Proton;
            var bundled = Path.Combine(dir, "files", "bin", "wine");
            if (File.Exists(bundled)) return bundled;
        }
        return WineBinary(config);
    }

    private static string? SteamRoot()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[] { Path.Combine(home, ".steam", "steam"), Path.Combine(home, ".local", "share", "Steam") }
            .FirstOrDefault(Directory.Exists);
    }
}

public enum WineToolOutcome { Exited, CouldNotStart, TimedOut }

public sealed record WineToolRun(string Command, WineToolOutcome Outcome, int ExitCode, string Output, string? Problem)
{
    public bool Succeeded => Outcome == WineToolOutcome.Exited && ExitCode == 0;

    public static WineToolRun NotStarted(string command, string reason) =>
        new(command, WineToolOutcome.CouldNotStart, -1, "", $"Could not start {command}: {reason}");
}
