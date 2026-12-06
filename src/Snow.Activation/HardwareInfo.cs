using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text;

namespace Snow.Activation;

public sealed class HardwareInfo
{
    internal const string UnknownVendor = "Microsoft Corporation";
    internal const string UnknownValue = "None";
    internal const string UnknownInstallDate = "1970-01-0100:00:00.000000000+0000";

    public string BoardManufacturer { get; internal init; } = UnknownVendor;
    public string BoardSerial { get; internal init; } = UnknownValue;
    public string BiosManufacturer { get; internal init; } = UnknownVendor;
    public string BiosSerial { get; internal init; } = UnknownValue;
    public string OsInstallDate { get; internal init; } = UnknownInstallDate;
    public string OsSerial { get; internal init; } = UnknownValue;
    public string VolumeSerial { get; internal init; } = "00000000";
    public string Hostname { get; internal init; } = "";
    public string? GpuPnpId { get; internal init; }
    public IReadOnlyList<string> GpuCandidates { get; internal init; } = Array.Empty<string>();
    public IReadOnlyList<string> GpuCandidatesFull { get; internal init; } = Array.Empty<string>();
    public string CpuManufacturer { get; internal init; } = "";
    public string CpuBrand { get; internal init; } = "";
    public uint CpuEax { get; internal init; }
    public uint CpuEcx { get; internal init; }
    public uint CpuEdx { get; internal init; }
    public IReadOnlyList<HardwareFallback> Fallbacks { get; internal init; } = Array.Empty<HardwareFallback>();

    public static IReadOnlyList<HardwareField> HashedFields(uint version) => version switch
    {
        0 or 1 =>
        [
            HardwareField.BoardManufacturer, HardwareField.BoardSerial, HardwareField.Hostname,
            HardwareField.BiosManufacturer, HardwareField.BiosSerial, HardwareField.OsInstallDate, HardwareField.OsSerial,
        ],
        2 =>
        [
            HardwareField.BoardManufacturer, HardwareField.BoardSerial, HardwareField.BiosManufacturer, HardwareField.BiosSerial,
            HardwareField.OsInstallDate, HardwareField.OsSerial, HardwareField.VolumeSerial, HardwareField.Gpu, HardwareField.Cpu,
        ],
        _ =>
        [
            HardwareField.BoardManufacturer, HardwareField.BoardSerial, HardwareField.BiosManufacturer, HardwareField.BiosSerial,
            HardwareField.VolumeSerial, HardwareField.Gpu, HardwareField.Cpu,
        ],
    };

    public IReadOnlyList<HardwareFallback> UnknownHashedFields(uint version)
    {
        var hashed = HashedFields(version);
        return Fallbacks.Where(f => hashed.Contains(f.Field)).ToList();
    }

    public static HardwareInfo Gather() => OperatingSystem.IsWindows() ? GatherFromWindows() : GatherFromWine();

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static HardwareInfo GatherFromWindows()
    {
        var fallbacks = new List<HardwareFallback>();
        var board = WmiFirst("Win32_BaseBoard", fallbacks,
            (HardwareField.BoardManufacturer, "Manufacturer", UnknownVendor), (HardwareField.BoardSerial, "SerialNumber", UnknownValue));
        var bios = WmiFirst("Win32_BIOS", fallbacks,
            (HardwareField.BiosManufacturer, "Manufacturer", UnknownVendor), (HardwareField.BiosSerial, "SerialNumber", UnknownValue));
        var os = WmiFirst("Win32_OperatingSystem", fallbacks,
            (HardwareField.OsSerial, "SerialNumber", UnknownValue), (HardwareField.OsInstallDate, "InstallDate", UnknownInstallDate));
        var gpusFull = WindowsGpus(fallbacks);
        var cpu = ReadCpu(fallbacks);

        return Build(board, bios, os, gpusFull, VolumeSerialOfC(fallbacks), Environment.MachineName, cpu, fallbacks);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static List<string> WindowsGpus(List<HardwareFallback> fallbacks)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT PNPDeviceID, CurrentHorizontalResolution FROM Win32_VideoController");
            using var results = searcher.Get();
            var rows = results.Cast<ManagementBaseObject>()
                .Select(o => (Id: o["PNPDeviceID"]?.ToString() ?? "", Resolution: o["CurrentHorizontalResolution"] is uint r ? r : 0u))
                .Where(x => x.Id.Length > 0)
                .ToList();
            if (rows.Count == 0)
            {
                fallbacks.Add(new HardwareFallback(HardwareField.Gpu, "WMI Win32_VideoController listed no PNPDeviceID"));
                return [];
            }
            return rows
                .OrderByDescending(x => IsPciDisplay(x.Id) && x.Resolution > 0)
                .ThenByDescending(x => IsPciDisplay(x.Id))
                .ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Id)
                .ToList();
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            fallbacks.Add(new HardwareFallback(HardwareField.Gpu, $"WMI Win32_VideoController failed: {ex.Message}"));
            return [];
        }
    }

    private static bool IsPciDisplay(string pnpId) => pnpId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase);

    private static HardwareInfo GatherFromWine()
    {
        var fallbacks = new List<HardwareFallback>();
        (HardwareField Field, string Property, string Default)[] boardFields =
            [(HardwareField.BoardManufacturer, "Manufacturer", UnknownVendor), (HardwareField.BoardSerial, "SerialNumber", UnknownValue)];
        (HardwareField Field, string Property, string Default)[] biosFields =
            [(HardwareField.BiosManufacturer, "Manufacturer", UnknownVendor), (HardwareField.BiosSerial, "SerialNumber", UnknownValue)];
        (HardwareField Field, string Property, string Default)[] osFields =
            [(HardwareField.OsSerial, "SerialNumber", UnknownValue), (HardwareField.OsInstallDate, "InstallDate", UnknownInstallDate)];
        (HardwareField Field, string Property, string Default)[] hostFields = [(HardwareField.Hostname, "Name", Environment.MachineName)];
        var (tables, volume) = Snow.Core.Platform.Wine.WmicAll([
            ("Win32_BaseBoard", boardFields.Select(f => f.Property).ToArray()),
            ("Win32_BIOS", biosFields.Select(f => f.Property).ToArray()),
            ("Win32_OperatingSystem", osFields.Select(f => f.Property).ToArray()),
            ("Win32_ComputerSystem", hostFields.Select(f => f.Property).ToArray()),
            ("Win32_VideoController", ["PNPDeviceID"]),
        ]);

        string[] Get(string wmiClass, List<Dictionary<string, string>> rows, (HardwareField Field, string Property, string Default)[] fields) =>
            fields.Select(f =>
            {
                var value = rows.Select(r => r.GetValueOrDefault(f.Property)).FirstOrDefault(v => !string.IsNullOrEmpty(v));
                if (value is not null) return value;
                fallbacks.Add(new HardwareFallback(f.Field, rows.Count == 0
                    ? $"wine wmic {wmiClass} returned nothing"
                    : $"wine wmic {wmiClass} has no {f.Property}"));
                return f.Default;
            }).ToArray();

        var board = Get("Win32_BaseBoard", tables[0], boardFields);
        var bios = Get("Win32_BIOS", tables[1], biosFields);
        var os = Get("Win32_OperatingSystem", tables[2], osFields);
        var hostname = Get("Win32_ComputerSystem", tables[3], hostFields)[0];
        var gpusFull = tables[4]
            .Select(r => r.GetValueOrDefault("PNPDeviceID") ?? "").Where(g => g.Length > 0)
            .OrderBy(g => g.Contains("VEN_0005&", StringComparison.OrdinalIgnoreCase)).ToList();
        if (gpusFull.Count == 0)
            fallbacks.Add(new HardwareFallback(HardwareField.Gpu, "wine wmic Win32_VideoController listed no PNPDeviceID"));
        if (volume == 0)
            fallbacks.Add(new HardwareFallback(HardwareField.VolumeSerial, "wine cmd /c vol c: gave no serial"));
        var cpu = ReadCpu(fallbacks);

        return Build(board, bios, os, gpusFull, volume, hostname, cpu, fallbacks);
    }

    private static HardwareInfo Build(string[] board, string[] bios, string[] os, List<string> gpusFull, uint volume,
        string hostname, (string Manufacturer, string Brand, uint Eax, uint Ecx, uint Edx) cpu, List<HardwareFallback> fallbacks)
    {
        var gpus = gpusFull.Select(TrimPnp).ToList();
        return new HardwareInfo
        {
            BoardManufacturer = board[0],
            BoardSerial = board[1],
            BiosManufacturer = bios[0],
            BiosSerial = bios[1],
            OsSerial = os[0],
            OsInstallDate = os[1],
            VolumeSerial = $"{volume:x8}",
            GpuPnpId = gpus.FirstOrDefault(),
            GpuCandidates = gpus,
            GpuCandidatesFull = gpusFull,
            Hostname = hostname,
            CpuManufacturer = cpu.Manufacturer,
            CpuBrand = cpu.Brand,
            CpuEax = cpu.Eax,
            CpuEcx = cpu.Ecx,
            CpuEdx = cpu.Edx,
            Fallbacks = fallbacks,
        };
    }

    public string Hash(uint version) => Hash(DefaultInputs(version));

    public string BuildHashString(uint version) => BuildHashString(DefaultInputs(version));

    internal HashInputs DefaultInputs(uint version) =>
        new(version, Hostname, OsInstallDate, GpuPnpId ?? UnknownValue, ZeroPadHex: version >= 4);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350", Justification = "EA's OOA hardware hash is SHA-1; it must match theirs. Not used for security here.")]
    internal string Hash(HashInputs inputs)
    {
        var digest = SHA1.HashData(Encoding.UTF8.GetBytes(BuildHashString(inputs)));
        return inputs.ZeroPadHex
            ? Convert.ToHexString(digest).ToLowerInvariant()
            : string.Concat(digest.Select(b => b.ToString("x", CultureInfo.InvariantCulture)));
    }

    internal string BuildHashString(HashInputs inputs)
    {
        var parts = new List<string> { BoardManufacturer, BoardSerial };
        var edx = $"{CpuEdx:x8}";
        var edxEax = $"{CpuEdx:X8}{CpuEax:X8}";
        var ecx = $"{CpuEcx:x8}";

        switch (inputs.Version)
        {
            case 0 or 1:
                parts.AddRange([inputs.Hostname, BiosManufacturer, BiosSerial, inputs.OsInstallDate, OsSerial]);
                break;
            case 2:
                parts.AddRange([BiosManufacturer, BiosSerial, inputs.OsInstallDate, OsSerial, VolumeSerial, inputs.Gpu, CpuManufacturer, edx, ecx]);
                break;
            case 3:
                parts.AddRange([BiosManufacturer, BiosSerial, VolumeSerial, inputs.Gpu, CpuManufacturer, edx, ecx]);
                break;
            default:
                parts.AddRange([BiosManufacturer, BiosSerial, VolumeSerial, inputs.Gpu, CpuManufacturer, edxEax]);
                break;
        }

        var sb = new StringBuilder(string.Join(";", parts));
        sb.Append(';');
        if (inputs.Version >= 2) { sb.Append(inputs.Version == 3 ? CpuBrand.TrimEnd('\0') : CpuBrand); sb.Append(';'); }
        return sb.ToString();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string[] WmiFirst(string wmiClass, List<HardwareFallback> fallbacks,
        params (HardwareField Field, string Property, string Default)[] fields)
    {
        var values = fields.Select(f => f.Default).ToArray();
        var query = $"SELECT {string.Join(", ", fields.Select(f => f.Property))} FROM {wmiClass}";
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            using var results = searcher.Get();
            var first = results.Cast<ManagementBaseObject>().FirstOrDefault();
            for (var i = 0; i < fields.Length; i++)
            {
                var value = first?[fields[i].Property]?.ToString();
                if (!string.IsNullOrEmpty(value)) values[i] = value;
                else fallbacks.Add(new HardwareFallback(fields[i].Field, first is null
                    ? $"WMI {wmiClass} returned no instance"
                    : $"WMI {wmiClass}.{fields[i].Property} is empty"));
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            fallbacks.AddRange(fields.Select(f => new HardwareFallback(f.Field, $"WMI {wmiClass} failed: {ex.Message}")));
        }
        return values;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static List<string> WmiAll(string wmiClass, string property, List<HardwareFallback> fallbacks)
    {
        var values = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT {property} FROM {wmiClass}");
            using var results = searcher.Get();
            foreach (var o in results)
            {
                var v = o[property]?.ToString();
                if (!string.IsNullOrEmpty(v)) values.Add(v);
            }
            if (values.Count == 0)
                fallbacks.Add(new HardwareFallback(HardwareField.Gpu, $"WMI {wmiClass} listed no {property}"));
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            fallbacks.Add(new HardwareFallback(HardwareField.Gpu, $"WMI {wmiClass} failed: {ex.Message}"));
        }
        return values;
    }

    private static string TrimPnp(string id)
    {
        var cut = id.LastIndexOf('\\');
        return cut > id.IndexOf('\\') ? id[..cut] : id;
    }

    private static (string Manufacturer, string Brand, uint Eax, uint Ecx, uint Edx) ReadCpu(List<HardwareFallback> fallbacks)
    {
        if (!X86Base.IsSupported)
        {
            fallbacks.Add(new HardwareFallback(HardwareField.Cpu, "CPUID is not available on this processor"));
            return ("", new string('\0', 47), 0, 0, 0);
        }

        var (_, ebx0, ecx0, edx0) = X86Base.CpuId(0, 0);
        var manBytes = new byte[12];
        BitConverter.GetBytes(ebx0).CopyTo(manBytes, 0);
        BitConverter.GetBytes(edx0).CopyTo(manBytes, 4);
        BitConverter.GetBytes(ecx0).CopyTo(manBytes, 8);
        var manufacturer = Encoding.Latin1.GetString(manBytes);

        var (eax1, _, ecx1, edx1) = X86Base.CpuId(1, 0);

        var brand = new List<byte>(48);
        var stop = false;
        foreach (var leaf in new[] { unchecked((int)0x80000002), unchecked((int)0x80000003), unchecked((int)0x80000004) })
        {
            if (stop) break;
            var (a, b, c, d) = X86Base.CpuId(leaf, 0);
            foreach (var reg in new[] { a, b, c, d })
            {
                foreach (var by in BitConverter.GetBytes(reg))
                {
                    if (by == 0) { stop = true; break; }
                    brand.Add(by);
                }
                if (stop) break;
            }
        }
        while (brand.Count < 47) brand.Add(0);
        var brandStr = Encoding.Latin1.GetString(brand.ToArray(), 0, 47);

        return (manufacturer, brandStr, (uint)eax1, (uint)ecx1, (uint)edx1);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static uint VolumeSerialOfC(List<HardwareFallback> fallbacks)
    {
        if (GetVolumeInformation(@"C:\", null, 0, out var serial, out _, out _, null, 0)) return serial;
        fallbacks.Add(new HardwareFallback(HardwareField.VolumeSerial,
            $"GetVolumeInformation(C:\\) failed: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}"));
        return 0;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1838", Justification = "Both buffers are always passed as null.")]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformation(
        string rootPathName, StringBuilder? volumeNameBuffer, int volumeNameSize,
        out uint volumeSerialNumber, out uint maximumComponentLength, out uint fileSystemFlags,
        StringBuilder? fileSystemNameBuffer, int fileSystemNameSize);
}

internal sealed record HashInputs(uint Version, string Hostname, string OsInstallDate, string Gpu, bool ZeroPadHex);
