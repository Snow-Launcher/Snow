using System.ComponentModel;
using System.Diagnostics;

namespace Snow.Core.Platform;

public sealed record SchemeRegistration(string Scheme, string? Problem)
{
    public bool Succeeded => Problem is null;

    public static SchemeRegistration Done(string scheme) => new(scheme, null);
}

public static class LinuxUrlHandler
{
    private static readonly TimeSpan XdgMimeTimeout = TimeSpan.FromSeconds(10);

    public static SchemeRegistration Register(string desktopFileName, string displayName, string exePath, string scheme)
    {
        var appsDir = ApplicationsDir;
        Directory.CreateDirectory(appsDir);
        File.WriteAllText(Path.Combine(appsDir, desktopFileName),
            "[Desktop Entry]\n" +
            "Name=" + displayName + "\n" +
            "Exec=" + DesktopExec.For(exePath) + " %u\n" +
            "Type=Application\n" +
            "NoDisplay=true\n" +
            "MimeType=x-scheme-handler/" + scheme + ";\n");

        var mimeType = "x-scheme-handler/" + scheme;
        var manual = $"Run: xdg-mime default {desktopFileName} {mimeType}";
        var set = XdgMime("default", desktopFileName, mimeType);
        if (set.Problem is { } setProblem)
            return new SchemeRegistration(scheme, $"Could not register {scheme}:// links ({setProblem}). {manual}");
        var query = XdgMime("query", "default", mimeType);
        if (query.Problem is { } queryProblem)
            return new SchemeRegistration(scheme, $"Could not check the {scheme}:// link handler ({queryProblem}). {manual}");
        if (query.Output.Trim() != desktopFileName)
            return new SchemeRegistration(scheme,
                $"{scheme}:// links still open {(query.Output.Trim() is { Length: > 0 } other ? other : "nothing")}, not Snow. {manual}");
        return SchemeRegistration.Done(scheme);
    }

    private static (string Output, string? Problem) XdgMime(params string[] arguments)
    {
        var start = new ProcessStartInfo("xdg-mime")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return ("", "xdg-mime did not start");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(XdgMimeTimeout))
            {
                try { process.Kill(); }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
                return ("", $"xdg-mime {arguments[0]} did not finish within {XdgMimeTimeout.TotalSeconds:0} s");
            }
            if (process.ExitCode != 0)
            {
                var message = error.GetAwaiter().GetResult().Trim();
                return ("", $"xdg-mime {arguments[0]} exited with {process.ExitCode}{(message.Length > 0 ? ": " + message : "")}");
            }
            return (output.GetAwaiter().GetResult(), null);
        }
        catch (Win32Exception ex)
        {
            return ("", $"xdg-mime is not available: {ex.Message}");
        }
    }

    internal static string ApplicationsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "applications");

    public static bool Remove(string desktopFileName, string scheme)
    {
        var removed = false;
        var appsDir = ApplicationsDir;
        var desktopFile = Path.Combine(appsDir, desktopFileName);
        if (File.Exists(desktopFile)) { File.Delete(desktopFile); removed = true; }

        var entry = $"x-scheme-handler/{scheme}={desktopFileName}";
        foreach (var list in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "mimeapps.list"),
                     Path.Combine(appsDir, "mimeapps.list"),
                 })
        {
            if (!File.Exists(list)) continue;
            var lines = File.ReadAllLines(list);
            var kept = lines.Where(l => l.Trim() != entry && l.Trim() != entry + ";").ToArray();
            if (kept.Length == lines.Length) continue;
            File.WriteAllLines(list, kept);
            removed = true;
        }
        return removed;
    }
}
