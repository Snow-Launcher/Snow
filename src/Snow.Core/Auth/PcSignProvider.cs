using System.Globalization;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Snow.Core.Auth;

public sealed class PcSignProvider : IPcSignProvider
{
    private const string SignKeyV1 = "ISa3dpGOc8wW7Adn4auACSQmaccrOyR2";
    private const string SignKeyV2 = "nt5FfJbdPzNcl2pkC3zgjO43Knvscxft";

    public Task<string> CreateAsync(CancellationToken cancellationToken) =>
        Task.Run(Create, cancellationToken);

    private static readonly Lazy<HardwareIdentity> Hardware = new(HardwareIdentity.Read);

    public static IReadOnlyList<string> HardwareFallbacks => Hardware.Value.Fallbacks;

    public static string Create()
    {
        var hardware = Hardware.Value;
        var boardSerial = hardware.BoardSerial;
        var biosSerial = hardware.BiosSerial;
        var diskSerial = hardware.DiskSerial;
        var gpuPnpId = hardware.GpuPnpId;
        var mac = hardware.Mac;
        var mid = hardware.MachineId;

        uint gpuId = 0;
        var gpuMatch = System.Text.RegularExpressions.Regex.Match(gpuPnpId, @"DEV_(\w+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (gpuMatch.Success)
        {
            uint.TryParse(gpuMatch.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out gpuId);
        }

        var secretVersion = (RandomNumberGenerator.GetBytes(1)[0] & 1) == 0 ? "v1" : "v2";

        var payloadData = new Dictionary<string, object>
        {
            ["av"] = "v1",
            ["bsn"] = biosSerial,
            ["gid"] = gpuId,
            ["hsn"] = diskSerial,
        };
        if (!string.IsNullOrWhiteSpace(mac))
        {
            payloadData["mac"] = mac;
        }
        payloadData["mid"] = mid;
        payloadData["msn"] = boardSerial;
        payloadData["sv"] = secretVersion;
        payloadData["ts"] = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss:fff", CultureInfo.InvariantCulture);

        var json = JsonSerializer.Serialize(payloadData);
        var payload = Pkce.Base64Url(Encoding.UTF8.GetBytes(json));

        var signKey = secretVersion == "v1" ? SignKeyV1 : SignKeyV2;
        using var hmac = new HMACSHA256(Encoding.ASCII.GetBytes(signKey));
        var signature = hmac.ComputeHash(Encoding.ASCII.GetBytes(payload));

        return $"{payload}.{Pkce.Base64Url(signature)}";
    }

    private sealed record HardwareIdentity(
        string BoardSerial, string BiosSerial, string DiskSerial, string GpuPnpId, string? Mac, string MachineId,
        IReadOnlyList<string> Fallbacks)
    {
        public static HardwareIdentity Read()
        {
            var fallbacks = new List<string>();
            var readHardware = OperatingSystem.IsWindows();
            string Wmi(string query, string property, string fallback) =>
                readHardware && OperatingSystem.IsWindows() ? ReadWmiWindows(query, property, fallback, fallbacks) : fallback;

            var boardManufacturer = Wmi("SELECT Manufacturer FROM Win32_BaseBoard", "Manufacturer", "Microsoft Corporation");
            var boardSerial = Wmi("SELECT SerialNumber FROM Win32_BaseBoard", "SerialNumber", "None");
            var biosManufacturer = Wmi("SELECT Manufacturer FROM Win32_BIOS", "Manufacturer", "Microsoft Corporation");
            var biosSerial = Wmi("SELECT SerialNumber FROM Win32_BIOS", "SerialNumber", "None");
            var osInstallDate = Wmi("SELECT InstallDate FROM Win32_OperatingSystem", "InstallDate", "1970-01-0100:00:00.000000000+0000");
            var osSerial = Wmi("SELECT SerialNumber FROM Win32_OperatingSystem", "SerialNumber", "None");
            var diskSerial = Wmi("SELECT SerialNumber FROM Win32_DiskDrive WHERE Index = 0", "SerialNumber", "None");
            var gpuPnpId = Wmi("SELECT PNPDeviceID FROM Win32_VideoController", "PNPDeviceID", string.Empty);
            var mac = readHardware ? GetEaMacAddress(fallbacks) : null;

            var midSource = boardManufacturer + boardSerial + biosManufacturer + biosSerial
                            + osInstallDate + osSerial + (mac ?? string.Empty);
            var mid = Fnv1A64(Encoding.UTF8.GetBytes(midSource)).ToString(CultureInfo.InvariantCulture);
            return new HardwareIdentity(boardSerial, biosSerial, diskSerial, gpuPnpId, mac, mid, fallbacks);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string ReadWmiWindows(string query, string property, string fallback, List<string> fallbacks)
    {
        try
        {
            var scope = new System.Management.ManagementScope(@"\\.\root\CIMV2");
            var objectQuery = new System.Management.ObjectQuery(query);
            var options = new System.Management.EnumerationOptions
            {
                ReturnImmediately = true, Rewindable = false, Timeout = TimeSpan.FromSeconds(2),
            };
            using var searcher = new System.Management.ManagementObjectSearcher(scope, objectQuery, options);
            foreach (System.Management.ManagementObject item in searcher.Get())
            {
                var value = item[property]?.ToString();
                if (!string.IsNullOrEmpty(value))
                {
                    return value;
                }
            }
        }
        catch (Exception ex) when (ex is System.Management.ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            fallbacks.Add($"WMI query \"{query}\" failed ({ex.Message}); using \"{fallback}\".");
        }
        return fallback;
    }

    private static string? GetEaMacAddress(List<string> fallbacks)
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }
                var bytes = nic.GetPhysicalAddress().GetAddressBytes();
                if (bytes.Length > 0)
                {
                    return "$" + Convert.ToHexString(bytes).ToLowerInvariant();
                }
            }
        }
        catch (NetworkInformationException ex)
        {
            fallbacks.Add($"Could not list network interfaces ({ex.Message}); the device signature has no MAC address.");
        }
        return null;
    }

    private static ulong Fnv1A64(byte[] data)
    {
        unchecked
        {
            const ulong offset = 0xcbf29ce484222325;
            const ulong prime = 0x100000001b3;
            var hash = offset;
            foreach (var b in data)
            {
                hash ^= b;
                hash *= prime;
            }
            return hash;
        }
    }
}
