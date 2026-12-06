using Snow.Core.IO;

namespace Snow.Core.Tests;

public sealed class AtomicFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "snow-atomic-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Replacing_a_file_leaves_only_the_new_content()
    {
        var file = Path.Combine(_dir, "state", "wine.json");
        AtomicFile.WriteAllText(file, "old");

        AtomicFile.WriteAllLines(file, ["a", "b"]);

        Assert.Equal(["a", "b"], File.ReadAllLines(file));
        Assert.Equal([file], Directory.GetFiles(Path.GetDirectoryName(file)!));
    }
}
