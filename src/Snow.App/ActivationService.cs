using Snow.Activation;
using Snow.Core.Game;
using Snow.Core.Platform;

namespace Snow.App;

public enum ActivationOutcome
{
    NotNeeded,
    AlreadyValid,
    Activated,
    Failed,
}

public sealed class ActivationService
{
    private readonly SnowSession _session;

    public ActivationService(SnowSession session) => _session = session;

    public Task<ActivationOutcome> ActivateAsync(string contentId, string installDir, bool force, IReporter reporter,
        CancellationToken cancellationToken = default) =>
        ActivateAsync(contentId, installDir, force, quiet: false, reporter, cancellationToken);

    private const uint LastComputedOoaVersion = 3;

    public async Task EnsureLicenseAsync(GameProfile profile, string installDir, IReporter reporter, CancellationToken cancellationToken = default)
    {
        if (LicenseClient.DetectState(installDir) == OoaState.Disabled) return;
        if (WineInstallDate.Keep() is { } dateProblem) reporter.Warn(dateProblem);
        if (LicenseStore.KeepIssued(profile.ContentId) is { } storeProblem) reporter.Warn(storeProblem);
        var ooaVersion = LicenseClient.DetectVersion(installDir);
        if (NoMonitorWarning(profile.DisplayName, ooaVersion, ActiveMonitors.Count()) is { } noMonitor) reporter.Warn(noMonitor);
        var trustComputed = ooaVersion <= LastComputedOoaVersion;
        if (!trustComputed && LicenseStore.Read(profile.ContentId)?.MachineHash is null) return;
        if (LicenseChecks.Key(profile.ContentId) is { } key && LicenseStore.Read(profile.ContentId) is { MachineHash: { } hash } known && !NeedsRenewal(known) && LicenseChecks.Passed(key, hash)) return;
        ActivationOutcome outcome;
        try { outcome = await ActivateAsync(profile.ContentId, installDir, force: false, quiet: true, reporter, cancellationToken, trustComputed).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested) { outcome = ActivationOutcome.Failed; }
        if (outcome is ActivationOutcome.AlreadyValid or ActivationOutcome.Activated)
        {
            if (LicenseChecks.Key(profile.ContentId) is { } checkedKey && LicenseStore.Read(profile.ContentId)?.MachineHash is { } checkedHash)
                LicenseChecks.Remember(checkedKey, checkedHash);
            return;
        }
        if (outcome == ActivationOutcome.Failed)
            reporter.Warn($"{profile.DisplayName}'s license has expired or doesn't match this {(Wine.IsNeeded ? "Wine prefix" : "PC")}, and Snow couldn't renew it, " +
                          $"so the game may say it can't activate. Renewing needs an internet connection once: snow activate {profile.Id}");
    }

    private async Task<ActivationOutcome> ActivateAsync(string contentId, string installDir, bool force, bool quiet, IReporter reporter,
        CancellationToken cancellationToken, bool trustComputed = false)
    {
        var state = LicenseClient.DetectState(installDir);
        if (state == OoaState.Disabled)
        {
            if (!quiet) reporter.Info("This game has no Core/ activation — no license needed.");
            return ActivationOutcome.NotNeeded;
        }
        var ooaVersion = LicenseClient.DetectVersion(installDir);
        HardwareInfo? hardware = null;
        HardwareInfo Hardware() => hardware ??= HardwareInfo.Gather();

        var existing = LicenseStore.Read(contentId);
        var expired = existing is not null && NeedsRenewal(existing);
        var wrongSnowLicense = existing?.IsWrongSnowLicense(ooaVersion, () => Hardware().Hash(ooaVersion)) == true;
        var useExisting = !trustComputed && !wrongSnowLicense && ooaVersion >= 2 && existing?.MachineHash is not null;
        var machineHash = useExisting ? existing!.MachineHash! : Hardware().Hash(ooaVersion);

        if (!force)
        {
            if (existing is { HasGameToken: true } && existing.MachineHash == machineHash)
            {
                if (LicenseStore.RememberGameToken(contentId).Failure is { } backupProblem) reporter.Warn(backupProblem);
                if (!quiet) reporter.Info($"License for {contentId} is already valid for this machine (activated by the game); keeping it.");
                return ActivationOutcome.AlreadyValid;
            }
            if (!expired && existing?.MachineHash is { } valid && valid == machineHash)
            {
                if (!quiet) reporter.Info($"License for {contentId} is already valid for this machine; keeping it. (Re-request with --force.)");
                return ActivationOutcome.AlreadyValid;
            }
            if (LicenseStore.RestoreRemembered(contentId, machineHash) || (useExisting && LicenseStore.RestoreRemembered(contentId, Hardware().Hash(ooaVersion))))
            {
                reporter.Info($"Installed the license the game activated earlier on this machine: {LicenseStore.PathFor(contentId)}");
                return ActivationOutcome.AlreadyValid;
            }
        }
        if (!force && (!useExisting || expired) && LicenseStore.RestoreIssued(contentId, machineHash))
        {
            reporter.Info($"Installed the license EA issued earlier for this machine: {LicenseStore.PathFor(contentId)}");
            return ActivationOutcome.AlreadyValid;
        }
        if (expired && existing?.MachineHash == machineHash)
            reporter.Info("This game's license has expired; renewing it ...");
        if (!useExisting && existing?.MachineHash is { } old && old != machineHash)
            reporter.Info(wrongSnowLicense
                ? "Snow requested this game's license for a wrong or old description of this PC; renewing it ..."
                : quiet
                ? "The game's license doesn't match this machine any more (a new Wine prefix changes it); renewing it ..."
                : "This machine's hardware hash changed since the last activation; re-keying the license.");
        if (!quiet) reporter.Info($"Machine hash source: {(useExisting ? "existing license" : $"computed (OOA v{ooaVersion})")}");
        if (!useExisting) WarnUnknownHardware(Hardware(), ooaVersion, reporter);

        var accessToken = await _session.GetAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        if (accessToken is null) { reporter.Warn(NotSignedInException.Hint); return ActivationOutcome.Failed; }

        if (!quiet) reporter.Info($"Activating {contentId} (OOA v{ooaVersion}, state {state}) ...");
        try
        {
            var (signature, body) = await LicenseClient.RequestLicenseAsync(contentId, machineHash, accessToken, cancellationToken)
                .ConfigureAwait(false);
            var signatureBytes = state == OoaState.SignatureDecoded
                ? Convert.FromBase64String(signature)
                : System.Text.Encoding.ASCII.GetBytes(signature);
            if (LicenseStore.KeepIssued(contentId) is { } oldProblem) reporter.Warn(oldProblem);
            LicenseStore.Write(contentId, signatureBytes, body);
            if (LicenseStore.KeepIssued(contentId) is { } newProblem) reporter.Warn(newProblem);
            reporter.Info($"License written: {LicenseStore.PathFor(contentId)}");
            return ActivationOutcome.Activated;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            reporter.Warn($"Activation failed: {ex.Message}");
            return ActivationOutcome.Failed;
        }
    }

    private static bool NeedsRenewal(OoaLicense license) => !license.HasGameToken && license.IsExpired(DateTimeOffset.UtcNow);

    internal static string? NoMonitorWarning(string game, uint ooaVersion, int? activeMonitors) =>
        ooaVersion is 2 or 3 && activeMonitors == 0
            ? $"No monitor is active, for example because the laptop's lid is closed. {game} then takes this for a different PC and " +
              "requests another license from EA, which limits how many PCs can use a game. Open the lid or connect a monitor before you start it."
            : null;

    internal static void WarnUnknownHardware(HardwareInfo hardware, uint ooaVersion, IReporter reporter)
    {
        var unknown = hardware.UnknownHashedFields(ooaVersion);
        if (unknown.Count == 0) return;
        reporter.Warn("Snow couldn't read part of this PC's hardware, so the license may not match it: "
            + string.Join("; ", unknown.Select(f => $"{f.Field} ({f.Reason})")));
    }
}
