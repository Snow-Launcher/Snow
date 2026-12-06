using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Snow.Core.Platform;

[SupportedOSPlatform("windows")]
public static class ShellGameLaunch
{
    public static bool TryStart(string fileName, string arguments, string workingDirectory,
        IReadOnlyDictionary<string, string> environment, out string? problem)
    {
        problem = null;
        var script = Path.Combine(Path.GetTempPath(), $"snow-launch-{Guid.NewGuid():N}.cmd");
        try
        {
            File.WriteAllText(script, BuildScript(fileName, arguments, workingDirectory, environment), new UTF8Encoding(false));
            var result = ShellExecute(IntPtr.Zero, "open", script, null, null, ShowHide);
            if ((long)result <= 32)
            {
                problem = $"ShellExecute returned {(long)result}";
                TryDelete(script);
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = ex.Message;
            TryDelete(script);
            return false;
        }
    }

    private static string BuildScript(string fileName, string arguments, string workingDirectory, IReadOnlyDictionary<string, string> environment)
    {
        var builder = new StringBuilder();
        builder.Append("@echo off\r\n");
        builder.Append("chcp 65001 >nul\r\n");
        foreach (var (key, value) in environment)
            builder.Append("set \"").Append(key).Append('=').Append(value.Replace("%", "%%")).Append("\"\r\n");
        if (Path.GetPathRoot(workingDirectory) is { Length: > 0 })
            builder.Append("cd /d \"").Append(workingDirectory).Append("\"\r\n");
        builder.Append("start \"\" \"").Append(fileName).Append("\" ").Append(arguments).Append("\r\n");
        builder.Append("del \"%~f0\"\r\n");
        return builder.ToString();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private const int ShowHide = 0;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ShellExecute(IntPtr owner, string operation, string file, string? parameters, string? directory, int showCommand);
}
