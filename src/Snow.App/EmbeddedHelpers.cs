namespace Snow.App;

internal static class EmbeddedHelpers
{
    public static string? Extract(string name)
    {
        using var embedded = typeof(EmbeddedHelpers).Assembly.GetManifestResourceStream($"Snow.App.{name}");
        if (embedded is null) return null;
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Snow", "bin", name);
        using var copy = new MemoryStream();
        embedded.CopyTo(copy);
        var bytes = copy.ToArray();
        if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(bytes))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
        return file;
    }
}
