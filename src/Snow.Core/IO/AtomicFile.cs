namespace Snow.Core.IO;

public static class AtomicFile
{
    private const int MoveAttempts = 20;
    private static readonly TimeSpan MovePause = TimeSpan.FromMilliseconds(25);

    public static void WriteAllText(string path, string text) => Write(path, temp => File.WriteAllText(temp, text));

    public static void WriteAllLines(string path, IEnumerable<string> lines) => Write(path, temp => File.WriteAllLines(temp, lines));

    public static void WriteAllBytes(string path, byte[] bytes, DateTimeOffset? lastModified = null) => Write(path, temp =>
    {
        File.WriteAllBytes(temp, bytes);
        if (lastModified is { } t) File.SetLastWriteTimeUtc(temp, t.UtcDateTime);
    });

    private static void Write(string path, Action<string> fill)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Path.GetRandomFileName() + ".tmp";
        try
        {
            fill(temp);
            MoveOver(temp, path);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private static void MoveOver(string temp, string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(temp, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < MoveAttempts)
            {
                Thread.Sleep(MovePause);
            }
        }
    }
}
