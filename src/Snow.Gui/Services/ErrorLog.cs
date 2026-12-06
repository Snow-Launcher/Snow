using Snow.Core.Platform;

namespace Snow.Gui.Services;

public static class ErrorLog
{
    private const long MaxBytes = 1_000_000;
    private static readonly Lock Gate = new();

    public static string Path => System.IO.Path.Combine(DetachedStart.LogFolder, "errors.log");

    public static void Write(string what, Exception? ex)
    {
        if (ex is null) return;
        var entry = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Snow {Snow.App.SelfUpdate.InformationalText}: {what}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(DetachedStart.LogFolder);
                var file = new FileInfo(Path);
                if (file.Exists && file.Length > MaxBytes) File.WriteAllText(Path, "");
                File.AppendAllText(Path, entry);
            }
            catch (Exception io) when (io is IOException or UnauthorizedAccessException) { }
        }
    }
}
