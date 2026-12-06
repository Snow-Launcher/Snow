using System.Text;

namespace Snow.Activation;

public readonly record struct HashCandidate(string Recipe, string Hash);

public sealed class MachineHashSweep(HardwareInfo hardware)
{
    public string Dump(uint version)
    {
        static string Visible(string s) => s.Replace("\0", "\\0", StringComparison.Ordinal);
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"  board        : '{hardware.BoardManufacturer}' / '{hardware.BoardSerial}'");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  bios         : '{hardware.BiosManufacturer}' / '{hardware.BiosSerial}'");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  os           : date='{hardware.OsInstallDate}' sn='{hardware.OsSerial}'");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  volumeSerial : {hardware.VolumeSerial}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  gpuPnpId     : {hardware.GpuPnpId ?? HardwareInfo.UnknownValue}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  cpuManufact. : '{hardware.CpuManufacturer}'");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  cpuBrand     : '{Visible(hardware.CpuBrand)}' (len {hardware.CpuBrand.Length})");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  cpu eax/ecx/edx : {hardware.CpuEax:x8} / {hardware.CpuEcx:x8} / {hardware.CpuEdx:x8}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  hostname     : '{hardware.Hostname}'");
        foreach (var fallback in hardware.Fallbacks)
            sb.AppendLine(CultureInfo.InvariantCulture, $"  unknown      : {fallback.Field} ({fallback.Reason})");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  hashString(v{version}): {Visible(hardware.BuildHashString(version))}");
        return sb.ToString();
    }

    public IEnumerable<HashCandidate> HostnameAndDateVariants(uint version)
    {
        var baseline = hardware.DefaultInputs(version);
        var hostnames = new (string Label, string Value)[]
        {
            ("host", hardware.Hostname),
            ("host.upper", hardware.Hostname.ToUpperInvariant()),
            ("host.lower", hardware.Hostname.ToLowerInvariant()),
        };
        var dates = new List<(string Label, string Value)> { ("date.raw", hardware.OsInstallDate) };
        if (CimDateTime.TryNormalize(hardware.OsInstallDate, out var cim) && cim != hardware.OsInstallDate)
            dates.Add(("date.cim", cim));
        var pads = new[] { (Label: "x", Pad: false), (Label: "02x", Pad: true) };

        foreach (var h in hostnames)
        foreach (var d in dates)
        foreach (var p in pads)
        {
            var inputs = baseline with { Hostname = h.Value, OsInstallDate = d.Value, ZeroPadHex = p.Pad };
            yield return new HashCandidate($"{h.Label}/{d.Label}/{p.Label}", hardware.Hash(inputs));
        }
    }

    public IEnumerable<HashCandidate> GpuVariants(uint version)
    {
        var baseline = hardware.DefaultInputs(version);
        foreach (var gpu in hardware.GpuCandidates)
            yield return new HashCandidate(gpu, hardware.Hash(baseline with { Gpu = gpu }));
    }

    public IEnumerable<HashCandidate> All()
    {
        foreach (var version in new uint[] { 0, 1 })
        {
            foreach (var candidate in HostnameAndDateVariants(version))
                yield return candidate with { Recipe = $"v{version}/{candidate.Recipe}" };
        }

        var gpuVariants = new List<(string Label, string Value)> { ("none", HardwareInfo.UnknownValue) };
        foreach (var g in hardware.GpuCandidates)
        {
            gpuVariants.Add(("trim", g));
            gpuVariants.Add(("trim.lower", g.ToLowerInvariant()));
        }
        foreach (var g in hardware.GpuCandidatesFull)
        {
            gpuVariants.Add(("full", g));
            gpuVariants.Add(("full.lower", g.ToLowerInvariant()));
        }

        foreach (var version in new uint[] { 2, 3, 4 })
        foreach (var pad in new[] { false, true })
        foreach (var (label, gpu) in gpuVariants)
        {
            var inputs = hardware.DefaultInputs(version) with { Gpu = gpu, ZeroPadHex = pad };
            yield return new HashCandidate($"v{version}/pad={pad}/gpu={label}:{gpu}", hardware.Hash(inputs));
        }
    }
}
