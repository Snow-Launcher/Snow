namespace Snow.Cli;

internal sealed class ActivationCommands(GameResolver gameResolver, ActivationService activationService, InstallLocator locator, GameArgument gameArgument)
{
    internal async Task<int> ActivateAsync(string[] args)
    {
        var flagValues = new[] { CliSupport.ValueAfter(args, "--content"), CliSupport.ValueAfter(args, "--version") };
        var gameArgs = args.Where((a, i) => i == 0 || (!a.StartsWith('-') && !flagValues.Contains(a))).ToArray();
        var (alias, dirArg) = CliSupport.ParseGameAndDir(gameArgs);
        var contentArg = CliSupport.ValueAfter(args, "--content");
        var profile = contentArg is not null && dirArg is not null ? null
            : alias is null ? (await gameArgument.ResolveAsync(gameArgs)).Profile
            : await gameResolver.ResolveAsync(alias, ConsoleReporter.Instance);
        if (alias is null && contentArg is null && profile is null) return 2;
        var contentId = contentArg ?? profile?.ContentId;
        if (contentId is null)
        {
            Console.Error.WriteLine($"Could not resolve '{alias}' (sign in, or pass --content <id>).");
            return 2;
        }
        var gameDir = dirArg ?? (profile is null ? null : locator.Locate(profile, null)?.InstallDir);

        if (args.Contains("--restore"))
        {
            var restored = LicenseStore.Restore(contentId);
            Console.WriteLine(restored
                ? $"Restored the original license for {contentId} from backup."
                : $"No backup found for {contentId} (nothing to restore).");
            return restored ? 0 : 1;
        }

        if (args.Contains("--inspect"))
        {
            var lic = LicenseStore.Read(contentId);
            if (lic is null) { Console.WriteLine($"No readable license at {LicenseStore.PathFor(contentId)}."); return 1; }
            Console.WriteLine($"License {contentId}:");
            Console.WriteLine($"  MachineHash: {lic.MachineHash}");
            Console.WriteLine($"  ContentId  : {lic.ContentId}");
            Console.WriteLine($"  UserId     : {lic.UserId}");
            Console.WriteLine($"  StartTime  : {lic.StartTime}");
            Console.WriteLine($"  GrantTime  : {lic.GrantTime}");
            return 0;
        }

        if (args.Contains("--verify"))
        {
            var existing = LicenseStore.Read(contentId);
            if (existing?.MachineHash is not { } ground)
            {
                Console.Error.WriteLine($"No existing license for {contentId} to compare with.");
                return 1;
            }
            var dir = gameDir;
            var version = uint.TryParse(CliSupport.ValueAfter(args, "--version"), out var v) ? v
                : dir is not null ? LicenseClient.DetectVersion(dir) : 0u;

            var hw = HardwareInfo.Gather();
            var computed = hw.Hash(version);
            Console.WriteLine($"OOA version: {version}");
            if (args.Contains("--dump")) Console.WriteLine($"Hashed input: {hw.BuildHashString(version)}");
            Console.WriteLine($"License MachineHash: {ground}");
            Console.WriteLine($"This PC's hash     : {computed}");
            if (string.Equals(computed, ground, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine("Match: licenses Snow makes on this PC carry the hash the game expects.");
                return 0;
            }
            Console.WriteLine("Mismatch: a license Snow makes here would not match this one.");
            var sweep = new MachineHashSweep(hw);
            var gpuMatch = sweep.GpuVariants(version).Where(c => string.Equals(c.Hash, ground, StringComparison.OrdinalIgnoreCase))
                .Select(c => (string?)c.Recipe).FirstOrDefault();
            if (gpuMatch is not null)
                Console.WriteLine($"  The license matches this PC's GPU {gpuMatch}; re-activate so Snow uses it: snow activate {alias} --content {contentId} --force");
            else if (sweep.All().Where(c => string.Equals(c.Hash, ground, StringComparison.OrdinalIgnoreCase))
                         .Select(c => (string?)c.Recipe).FirstOrDefault() is { } other)
                Console.WriteLine($"  The license matches a different recipe ({other}).");
            foreach (var unknown in hw.UnknownHashedFields(version))
                Console.WriteLine($"  {unknown.Field} could not be read ({unknown.Reason}); a default went into the hash.");
            return 1;
        }

        var installDir = gameDir;
        if (installDir is null)
        {
            Console.Error.WriteLine($"{alias} install not found. Usage: snow activate [game] [dir] [--content id]");
            return 2;
        }

        var outcome = await activationService
            .ActivateAsync(contentId, installDir, args.Contains("--force"), ConsoleReporter.Instance);
        if (outcome == ActivationOutcome.Activated && LicenseStore.HasBackup(contentId))
            Console.WriteLine($"(Your previous license was backed up. Undo with: snow activate {alias} --content {contentId} --restore)");
        return outcome == ActivationOutcome.Failed ? 1 : 0;
    }
}
