using System.Diagnostics;
using Snow.Core.Platform;

namespace Snow.Core.Battlelog;

public sealed record GameLaunchResult(IReadOnlyList<string> Warnings)
{
    public IReadOnlyList<string> Notes { get; init; } = [];
}

public sealed class GameLauncher
{
    private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan WineSettle = TimeSpan.FromSeconds(3);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Kept an instance method so callers can later depend on an interface and be given a fake launcher in tests.")]
    public async Task<GameLaunchResult> LaunchAsync(GameLaunchRequest request, CancellationToken cancellationToken)
    {
        if (!File.Exists(request.ExecutablePath))
        {
            throw new InvalidOperationException($"Game executable not found: {request.ExecutablePath}");
        }

        var warnings = new List<string>();
        await StopRunningAsync(request.ExecutablePath, warnings, cancellationToken).ConfigureAwait(false);

        var workingDir = request.WorkingDirectory
                         ?? Path.GetDirectoryName(request.ExecutablePath)
                         ?? Environment.CurrentDirectory;

        if (Wine.IsNeeded && !Wine.EnsurePrefix())
        {
            throw new InvalidOperationException(Wine.PrefixProblem is { } problem
                ? $"Could not create the Wine prefix at {Wine.Prefix}: {problem}"
                : $"Could not create the Wine prefix at {Wine.Prefix}. Check: snow doctor");
        }

        var commandLine = string.IsNullOrWhiteSpace(request.ExtraArgs) ? request.CommandLine : (request.CommandLine + " " + request.ExtraArgs).Trim();
        var launchExe = !Wine.IsNeeded && OperatingSystem.IsWindows() && AntiCheatLauncher(request.ExecutablePath) is { } antiCheat
            ? antiCheat
            : request.ExecutablePath;
        var startInfo = Wine.IsNeeded
            ? Wine.StartInfo(request.ExecutablePath, commandLine, workingDir)
            : new ProcessStartInfo
            {
                FileName = launchExe,
                Arguments = commandLine,
                WorkingDirectory = workingDir,
                UseShellExecute = false,
            };

        request = await WithLaunchTokenAsync(request, warnings, cancellationToken).ConfigureAwait(false);

        foreach (var (key, value) in BuildEnvironment(request))
        {
            startInfo.Environment[key] = value;
        }
        foreach (var (key, value) in request.ExtraEnvironment ?? new Dictionary<string, string>())
        {
            startInfo.Environment[key] = value;
        }

        if (!Wine.IsNeeded && OperatingSystem.IsWindows() && UsesEaAntiCheat(request.ExecutablePath))
        {
            if (EaClientStandIn.KeepRunningFor(() => IsAnyRunningUnder(workingDir)) is { } standInProblem)
                warnings.Add($"The EA app's stand-in couldn't be started ({standInProblem}); the game may say it's installed in the wrong language.");
            var environment = startInfo.Environment.Where(e => e.Value is not null).ToDictionary(e => e.Key, e => e.Value!);
            if (ShellGameLaunch.TryStart(startInfo.FileName, startInfo.Arguments, startInfo.WorkingDirectory, environment, out var problem))
                return new GameLaunchResult(warnings);
            warnings.Add($"Could not start {Path.GetFileName(startInfo.FileName)} through the shell for its anti-cheat ({problem}); starting it directly.");
        }

        IReadOnlyList<string> notes = [];
        if (!Wine.IsNeeded && OperatingSystem.IsWindows() && request.ShowInSteamAs is { } steamAppId)
        {
            var hosted = await SteamGameHost.StartAsync(startInfo, steamAppId).ConfigureAwait(false);
            notes = hosted.Notes;
            if (hosted.GameStarted) return new GameLaunchResult(warnings) { Notes = notes };
        }

        var detached = DetachedStart.Detach(startInfo, Path.GetFileNameWithoutExtension(request.ExecutablePath));
        if (detached.LogProblem is { } logProblem) warnings.Add(logProblem);
        using var process = Process.Start(detached.Start)
                      ?? throw new InvalidOperationException("Failed to start the game process.");
        return new GameLaunchResult(warnings) { Notes = notes };
    }

    public static async Task<GameLaunchRequest> WithLaunchTokenAsync(GameLaunchRequest request, List<string> warnings, CancellationToken cancellationToken)
    {
        if (request.OoaAuthToken is not null) return request;
        try
        {
            return request with
            {
                OoaAuthToken = await Snow.Core.Auth.OoaLaunchToken.RequestAsync(request.AccessToken, cancellationToken).ConfigureAwait(false),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException
                                   || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            warnings.Add($"No EA launch token ({ex.Message}); the game may ask you to sign in.");
            return request;
        }
    }

    public static bool UsesEaAntiCheat(string executablePath) => AntiCheatLauncher(executablePath) is not null;

    public static string? AntiCheatLauncherIn(string installDir) =>
        Path.Combine(installDir, "EAAntiCheat.GameServiceLauncher.exe") is var launcher && File.Exists(launcher) ? launcher : null;

    private static string? AntiCheatLauncher(string executablePath) =>
        Path.GetDirectoryName(executablePath) is { } dir ? AntiCheatLauncherIn(dir) : null;

    public static bool IsRunning(string executablePath)
    {
        var (verified, unverified) = FindRunning(executablePath);
        foreach (var p in verified.Concat(unverified)) p.Dispose();
        return verified.Count + unverified.Count > 0;
    }

    public static bool IsAnyRunningUnder(string installDir)
    {
        if (string.IsNullOrWhiteSpace(installDir)) return false;
        return GameProcesses.RunningImagePaths().Any(path => IsGameImage(path, installDir));
    }

    public static bool IsGameImage(string path, string installDir)
    {
        var root = Path.GetFullPath(installDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
               !HelperFolders.Any(helper => path.StartsWith(root + helper + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] HelperFolders = ["__Installer", "Core"];

    private static async Task StopRunningAsync(string executablePath, List<string> warnings, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(executablePath);
        var (verified, unverified) = FindRunning(executablePath);
        foreach (var p in unverified)
        {
            using (p) warnings.Add($"Left {name} (pid {p.Id}) running: its path can't be read, so it may belong to another install.");
        }
        if (verified.Count == 0) return;

        var stillRunning = new List<string>();
        foreach (var p in verified)
        {
            using (p)
            {
                if (await KillAndWaitAsync(p, cancellationToken).ConfigureAwait(false) is { } problem) stillRunning.Add(problem);
            }
        }
        if (stillRunning.Count > 0)
        {
            throw new InvalidOperationException(
                $"The running {name} could not be closed ({string.Join("; ", stillRunning)}). Close it, then try again.");
        }
        if (Wine.IsNeeded) await Task.Delay(WineSettle, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> KillAndWaitAsync(Process process, CancellationToken cancellationToken)
    {
        var pid = process.Id;
        try
        {
            process.Kill();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return $"pid {pid}: {ex.Message}";
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ExitWait);
        try
        {
            await GameProcesses.WaitForExitAsync(process, timeout.Token).ConfigureAwait(false);
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return $"pid {pid} still running after {ExitWait.TotalSeconds:0} s";
        }
    }

    private static (List<Process> Verified, List<Process> Unverified) FindRunning(string executablePath)
    {
        var name = Path.GetFileNameWithoutExtension(executablePath);
        var verified = new List<Process>();
        var unverified = new List<Process>();
        foreach (var p in GameProcesses.Find(name))
        {
            var path = GameProcesses.ImagePath(p);
            if (path is null) unverified.Add(p);
            else if (string.Equals(path, executablePath, StringComparison.OrdinalIgnoreCase)) verified.Add(p);
            else p.Dispose();
        }
        return (verified, unverified);
    }

    public static Dictionary<string, string> BuildEnvironment(GameLaunchRequest r)
    {
        var env = new Dictionary<string, string>
        {
            ["EAFreeTrialGame"] = "false",
            ["EAAuthCode"] = "NeedsAFreshAuthCode",
            ["EALaunchOfflineMode"] = "false",
            ["OriginSessionKey"] = Guid.NewGuid().ToString(),
            ["EAGameLocale"] = r.Locale,
            ["EALaunchEnv"] = "production",
            ["EALaunchEAID"] = r.PlayerName,
            ["EAUseIGOAPI"] = "1",
            ["EALaunchUserAuthToken"] = r.OoaAuthToken ?? r.AccessToken,
            ["EAGenericAuthToken"] = r.AccessToken,
            ["EAAccessTokenJWS"] = r.AccessToken,
            ["EALaunchCode"] = "unavailable",
            ["EARtPLaunchCode"] = RtpHandshake.Create(),
            ["EAExternalSource"] = "EA",
            ["EAEntitlementSource"] = "EA",
            ["ContentId"] = r.ContentId,
            ["EAConnectionId"] = string.IsNullOrEmpty(r.OfferId) ? r.ContentId : r.OfferId,
            ["EALaunchOwner"] = "EA",
            ["OPENSSL_ia32cap"] = "~0x200000200000000",
        };

        if (!string.IsNullOrWhiteSpace(r.SteamAppId))
        {
            env["SteamAppId"] = r.SteamAppId;
            env["SteamGameId"] = r.SteamAppId;
        }

        if (!string.IsNullOrEmpty(r.OfferId)) env["EALicenseToken"] = r.OfferId;

        if (r.LsxPort is { } port)
        {
            env["EALsxPort"] = port.ToString(CultureInfo.InvariantCulture);
        }

        return env;
    }
}

public sealed record GameLaunchRequest
{
    public required string ExecutablePath { get; init; }
    public string? WorkingDirectory { get; init; }
    public required string CommandLine { get; init; }
    public required string AccessToken { get; init; }
    public required string PlayerName { get; init; }
    public required string ContentId { get; init; }
    public string? OfferId { get; init; }
    public string? OoaAuthToken { get; init; }
    public string Locale { get; init; } = "en_US";

    public string? ExtraArgs { get; init; }

    public IReadOnlyDictionary<string, string>? ExtraEnvironment { get; init; }

    public int? LsxPort { get; init; }

    public string? SteamAppId { get; init; }

    public string? ShowInSteamAs { get; init; }
}
