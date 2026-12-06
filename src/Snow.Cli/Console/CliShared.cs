namespace Snow.Cli;

internal static class CliJson
{
    public static readonly System.Text.Json.JsonSerializerOptions Indented = new() { WriteIndented = true };
    public static readonly System.Text.Json.JsonSerializerOptions IndentedEnums = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };
}

internal static class CliArrays
{
    public static readonly string[] Echo32BitCheck = { "/c", "echo", "snow-32bit-ok" };
    public static readonly string[] LibDirs32 = { "/usr/lib/i386-linux-gnu", "/usr/lib32" };
    public static readonly string[] LibDirs64 = { "/usr/lib/x86_64-linux-gnu", "/usr/lib64", "/usr/lib" };
}
