using Snow.Core.Game;

namespace Snow.Core.Tests;

internal static class TestProfiles
{
    public static readonly GameProfile Bf3 = new(
        Id: "bf3", DisplayName: "Battlefield 3", ExecutableName: "bf3.exe",
        RegistryKey: @"SOFTWARE\EA Games\Battlefield 3", RegistryKeyFallback: @"SOFTWARE\EA Games\Battlefield 3",
        RegistryValue: "Install Dir", ContentId: "71067", PipeName: "venice_snowroller",
        ProcessName: "bf3");

    public static readonly GameProfile Bf4 = new(
        Id: "bf4", DisplayName: "Battlefield 4", ExecutableName: "bf4.exe",
        RegistryKey: @"SOFTWARE\EA Games\Battlefield 4", RegistryKeyFallback: @"SOFTWARE\EA Games\Battlefield 4",
        RegistryValue: "Install Dir", ContentId: "76889", PipeName: "", ProcessName: "bf4");
}
