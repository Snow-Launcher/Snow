using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

internal sealed class VuLauncher(LaunchContext context)
{
    private volatile bool _followingVu;
    private volatile bool _vuOnServer;
    private DateTime _vuLastLine;

    public event Action<GameProfile>? VuStarted;

    public static GameProfile ProfileFor(GameProfile bf3) => bf3 with
    {
        Id = "vu", DisplayName = "Venice Unleashed", ProcessName = VeniceUnleashed.ProcessName, PipeName = "", BattlelogTag = "",
    };
    public event Action<string, string?>? VuServerJoined;
    public event Action<string>? VuConsoleLine;
    public event Action? VuServerLeft;

    public async Task<bool> InstallAsync(IReporter reporter, CancellationToken cancellationToken)
    {
        if (!await context.Prefix.EnsureAsync(reporter, cancellationToken).ConfigureAwait(false)) return false;
        reporter.Info($"Downloading Venice Unleashed to {VeniceUnleashed.ClientDir} ...");
        try { await VeniceUnleashed.InstallAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            reporter.Warn($"Could not install Venice Unleashed: {ex.Message}");
            return false;
        }
        reporter.Info("Venice Unleashed installed. Start it with: snow launch vu");
        return true;
    }

    public async Task<bool> LaunchAsync(VuLaunchOptions options, IReporter reporter, CancellationToken cancellationToken)
    {
        var session = context.Session;
        var account = await session.GetAccountAsync(cancellationToken).ConfigureAwait(false);
        if (account is null || await session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false) is null)
        {
            reporter.Warn(NotSignedInException.Hint);
            return false;
        }
        var bf3 = await context.Resolver.ResolveAsync(KnownGames.Bf3.Alias, reporter, cancellationToken).ConfigureAwait(false);
        var install = bf3 is null ? null : context.Locator.Locate(bf3, options.Bf3Dir);
        if (bf3 is null || install is null)
        {
            reporter.Warn("Venice Unleashed needs Battlefield 3. Run: snow download bf3   (or pass --bf3 <dir>)");
            return false;
        }
        if (UnfinishedUpdate.Refuse(install, reporter)) return false;
        if (DownloadJobs.BlockingLaunch(bf3.Id, install.InstallDir) is { } busy)
        {
            reporter.Warn("Venice Unleashed runs on Battlefield 3's files: " + DownloadJobs.BlockedText(busy, bf3.DisplayName));
            return false;
        }
        if (!await context.Prefix.EnsureAsync(reporter, cancellationToken).ConfigureAwait(false)) return false;
        if (!VeniceUnleashed.IsInstalled && !await InstallAsync(reporter, cancellationToken).ConfigureAwait(false)) return false;
        if (!context.TryProfile("vu", options.Profile, reporter, out var vuProfile)) return false;
        var arguments = (options.ExtraArgs + " " + vuProfile?.Args).Trim();
        var isServer = VeniceUnleashed.RoleOf(arguments) == VuRole.Server;
        if (IsRunning(isServer))
        {
            reporter.Warn(isServer ? "A Venice Unleashed server is already running." : "Venice Unleashed is already running.");
            return false;
        }
        var besideOther = IsRunning(!isServer);
        if (!besideOther && !await PrefixLeftovers.ReadyAsync("Venice Unleashed", null, reporter, cancellationToken).ConfigureAwait(false)) return false;
        await context.Activation.EnsureLicenseAsync(bf3, install.InstallDir, reporter, cancellationToken).ConfigureAwait(false);

        var shared = context.SharedLsx;
        LsxHost? ownLsx = null;
        IDisposable? stub = null;
        if (options.UseLsx)
        {
            if (shared is not null) shared.EnsureStarted();
            else
            {
                ownLsx = context.OwnLsx(account, new[] { bf3 }, reporter, options.Verbose);
                if (!ownLsx.EnsureStarted())
                {
                    reporter.Warn("VU will use whatever is serving LSX (snow serve --lsx or the EA app).");
                    ownLsx.Dispose();
                    ownLsx = null;
                }
                else if (context.Wine.IsNeeded || options.StubEa) stub = EaStub.Apply(reporter);
            }
        }
        try
        {
            var start = VeniceUnleashed.StartInfo(install.InstallDir, arguments);
            if (besideOther && Wine.IsNeeded && Wine.Config.Runner == WineRunner.Umu) start.Environment["PROTON_VERB"] = "runinprefix";
            foreach (var (key, value) in vuProfile?.Variables ?? new Dictionary<string, string>()) start.Environment[key] = value;
            var follow = shared is not null;
            if (follow) { start.RedirectStandardOutput = true; start.RedirectStandardError = true; }
            var vu = System.Diagnostics.Process.Start(start);
            if (vu is null) { reporter.Warn("Could not start Venice Unleashed."); return false; }
            if (!isServer) _ = StartDiscordBridgeOnceRunningAsync(reporter);
            if (follow && isServer) _ = FollowServerOutputAsync(vu);
            else if (follow)
            {
                VuStarted?.Invoke(ProfileFor(bf3));
                _followingVu = true;
                _ = FollowOutputAsync(vu, reporter);
            }
            else vu.Dispose();
            reporter.Info($"Started {(isServer ? "a Venice Unleashed server" : "Venice Unleashed")} (Battlefield 3 at {install.InstallDir}).");
            if (ownLsx is null) return true;

            reporter.Info("Hosting LSX while VU runs.");
            try
            {
                if (!await AppearsAsync(isServer, cancellationToken).ConfigureAwait(false))
                {
                    reporter.Warn($"Venice Unleashed's process didn't appear within {VuAppearLimit.TotalMinutes:0} minutes; LSX server stopped.");
                    return false;
                }
                while (IsRunning(isServer)) await Task.Delay(VuPoll, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            reporter.Info("Venice Unleashed exited; LSX server stopped.");
            return true;
        }
        finally
        {
            ownLsx?.Dispose();
            stub?.Dispose();
        }
    }

    private static readonly TimeSpan VuAppearLimit = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan VuPoll = TimeSpan.FromSeconds(2);

    private static async Task StartDiscordBridgeOnceRunningAsync(IReporter reporter)
    {
        try
        {
            if (await AppearsAsync(server: false, CancellationToken.None).ConfigureAwait(false)) DiscordBridge.Start(reporter);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { }
    }

    private static bool IsRunning(bool server) => server ? VeniceUnleashed.IsServerRunning : VeniceUnleashed.IsRunning;

    private static async Task<bool> AppearsAsync(bool server, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + VuAppearLimit;
        while (!IsRunning(server))
        {
            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(VuPoll, cancellationToken).ConfigureAwait(false);
        }
        return true;
    }

    public Task<bool> JoinAsync(string serverId, string? password, bool spectate, IReporter reporter, CancellationToken cancellationToken)
    {
        var request = $"vu://{(spectate ? "spectate" : "join")}/{Uri.EscapeDataString(serverId)}" +
                      (string.IsNullOrEmpty(password) ? "" : "/" + Uri.EscapeDataString(password));
        return VeniceUnleashed.IsRunning
            ? HandOverAsync(serverId, request, reporter, cancellationToken)
            : LaunchAsync(new VuLaunchOptions(ExtraArgs: $"\"{request}\""), reporter, cancellationToken);
    }

    private async Task FollowServerOutputAsync(System.Diagnostics.Process server)
    {
        async Task ReadAsync(StreamReader reader)
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line) VuConsoleLine?.Invoke(line);
        }
        try { await Task.WhenAll(ReadAsync(server.StandardOutput), ReadAsync(server.StandardError)).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        finally { server.Dispose(); }
    }

    private async Task FollowOutputAsync(System.Diagnostics.Process vu, IReporter reporter)
    {
        var joining = new System.Text.RegularExpressions.Regex(@"Connecting to VU server with ID \*([0-9a-fA-F-]+)\*");
        var frostbite = new System.Text.RegularExpressions.Regex(@"Connecting to frostbite server at ([0-9.]+:[0-9]+)");
        string? serverId = null;
        async Task ReadAsync(StreamReader reader)
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                _vuLastLine = DateTime.UtcNow;
                VuConsoleLine?.Invoke(line);
                if (line.Contains("Unloading VeniceEXT module 'vu'.", StringComparison.Ordinal))
                {
                    _vuOnServer = false;
                    VuServerLeft?.Invoke();
                    continue;
                }
                if (joining.Match(line) is { Success: true } j)
                {
                    serverId = j.Groups[1].Value;
                    _vuOnServer = true;
                    VuServerJoined?.Invoke(serverId, null);
                    ServerBookmarks.AddRecent("vu", serverId, null);
                }
                else if (frostbite.Match(line) is { Success: true } f && serverId is not null) VuServerJoined?.Invoke(serverId, f.Groups[1].Value);
            }
        }
        try { await Task.WhenAll(ReadAsync(vu.StandardOutput), ReadAsync(vu.StandardError)).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        catch (Exception ex) { reporter.Warn($"Stopped following Venice Unleashed's console: {ex.GetType().Name}: {ex.Message}"); }
        finally { _followingVu = false; _vuOnServer = false; vu.Dispose(); }
    }

    private async Task<bool> HandOverAsync(string serverId, string request, IReporter reporter, CancellationToken cancellationToken)
    {
        var joined = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var left = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnJoined(string id, string? _) { if (string.Equals(id, serverId, StringComparison.OrdinalIgnoreCase)) joined.TrySetResult(); }
        void OnLeft() => left.TrySetResult();
        VuServerJoined += OnJoined;
        VuServerLeft += OnLeft;
        try
        {
            var onServer = _followingVu && _vuOnServer;
            reporter.Info(onServer ? "Venice Unleashed is on a server: leaving it first." : "Venice Unleashed is running: handing it the server.");
            if (!await RunHandoverAsync(request, cancellationToken).ConfigureAwait(false))
            {
                reporter.Warn("Could not hand the server to Venice Unleashed.");
                return false;
            }
            if (!_followingVu)
            {
                reporter.Info("If VU only left its server, run the join again.");
                return true;
            }
            if (onServer)
            {
                if (!await WithinAsync(left.Task, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false))
                {
                    reporter.Warn("Venice Unleashed didn't leave its server.");
                    return false;
                }
                await QuietAsync(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);
                reporter.Info("Left; joining the new server.");
                for (var attempt = 1; attempt <= 2; attempt++)
                {
                    if (!await RunHandoverAsync(request, cancellationToken).ConfigureAwait(false)) return false;
                    if (await WithinAsync(joined.Task, TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false)) return true;
                }
            }
            else if (await WithinAsync(joined.Task, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false)) return true;
            reporter.Warn("Venice Unleashed didn't say it's joining.");
            return false;
        }
        finally
        {
            VuServerJoined -= OnJoined;
            VuServerLeft -= OnLeft;
        }
    }

    private async Task QuietAsync(TimeSpan quiet, TimeSpan limit, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + limit;
        while (DateTime.UtcNow < until && DateTime.UtcNow - _vuLastLine < quiet)
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> WithinAsync(Task task, TimeSpan limit, CancellationToken cancellationToken) =>
        await Task.WhenAny(task, Task.Delay(limit, cancellationToken)).ConfigureAwait(false) == task;

    private static async Task<bool> RunHandoverAsync(string request, CancellationToken cancellationToken)
    {
        using var handover = System.Diagnostics.Process.Start(VeniceUnleashed.HandoverInfo(request));
        if (handover is null) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try { await handover.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
        return handover.ExitCode == 0;
    }
}
