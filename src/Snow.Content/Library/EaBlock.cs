using System.Globalization;

namespace Snow.Content.Library;

public static class EaBlock
{
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    private static readonly Lock Gate = new();
    private static DateTime _until;
    private static DateTime _readAt;

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "ea-blocked.txt");

    public static DateTime? Until
    {
        get
        {
            lock (Gate)
            {
                var now = DateTime.UtcNow;
                if (now - _readAt > TimeSpan.FromSeconds(5))
                {
                    _readAt = now;
                    var stored = Read();
                    if (stored > _until) _until = stored;
                }
                return _until > now ? _until : null;
            }
        }
    }

    public static void Mark()
    {
        lock (Gate)
        {
            _until = DateTime.UtcNow + Pause;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                Snow.Core.IO.AtomicFile.WriteAllText(FilePath, _until.ToString("O", CultureInfo.InvariantCulture));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static string Message(DateTime until) =>
        $"EA's network is blocking Snow for sending too many requests; Snow waits until {until.ToLocalTime():HH:mm} before asking again";

    private static DateTime Read()
    {
        try
        {
            return File.Exists(FilePath) && DateTime.TryParse(File.ReadAllText(FilePath), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at)
                ? at.ToUniversalTime() : default;
        }
        catch (IOException) { return default; }
        catch (UnauthorizedAccessException) { return default; }
    }
}
