namespace Snow.Activation;

public enum HardwareField
{
    BoardManufacturer,
    BoardSerial,
    BiosManufacturer,
    BiosSerial,
    OsInstallDate,
    OsSerial,
    VolumeSerial,
    Hostname,
    Gpu,
    Cpu,
}

public sealed record HardwareFallback(HardwareField Field, string Reason);
