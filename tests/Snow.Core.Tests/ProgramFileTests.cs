using Snow.App;

namespace Snow.Core.Tests;

public sealed class ProgramFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("snow-program").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, string text, DateTime written)
    {
        var file = Path.Combine(_dir, name);
        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, written);
        return file;
    }

    [Fact]
    public void A_new_version_moved_into_place_is_noticed()
    {
        var app = Write("snow-app", "old", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        var program = new ProgramFile(app);
        Assert.False(program.Replaced);

        File.Move(app, app + ".old");
        Assert.False(program.Replaced);

        File.Move(Write("update", "new", new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc)), app);
        Assert.True(program.Replaced);
    }

    [Fact]
    public void Without_a_file_nothing_was_replaced()
    {
        Assert.False(new ProgramFile(null).Replaced);
        Assert.False(new ProgramFile(Path.Combine(_dir, "missing")).Replaced);
    }
}
