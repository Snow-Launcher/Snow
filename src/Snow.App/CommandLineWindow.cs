using System.Diagnostics;

namespace Snow.App;

public static class CommandLineWindow
{
    private const string Hint = "Type 'snow help' to see every command.";

    internal static readonly IReadOnlyList<(string Program, string[] Before)> Terminals =
    [
        ("xdg-terminal-exec", []),
        ("x-terminal-emulator", ["-e"]),
        ("konsole", ["-e"]),
        ("ptyxis", ["--"]),
        ("gnome-terminal", ["--"]),
        ("kgx", ["--"]),
        ("xfce4-terminal", ["-x"]),
        ("mate-terminal", ["-x"]),
        ("alacritty", ["-e"]),
        ("kitty", []),
        ("foot", []),
        ("ghostty", ["-e"]),
        ("wezterm", ["start", "--"]),
        ("xterm", ["-e"]),
    ];

    public static string? Open()
    {
        if (GameShortcuts.CliPath() is not { } cli) return "Snow's command line isn't installed. Start the app you downloaded from Snow's website once; it installs it.";
        if ((OperatingSystem.IsWindows() ? Windows() : Linux(FindOnPath)) is not { } start) return "Snow found no terminal program to open. Open one yourself and type: snow help";
        start.UseShellExecute = false;
        start.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        start.Environment["PATH"] = Path.GetDirectoryName(cli) + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        try
        {
            using var _ = Process.Start(start);
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex) { return $"Snow couldn't open a terminal ({ex.Message}). Open one yourself and type: snow help"; }
    }

    private static ProcessStartInfo Windows() =>
        new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/K title Snow&echo {Hint}&echo.");

    internal static ProcessStartInfo? Linux(Func<string, string?> find)
    {
        foreach (var (program, before) in Terminals)
        {
            if (find(program) is not { } path) continue;
            var start = new ProcessStartInfo(path);
            foreach (var argument in before) start.ArgumentList.Add(argument);
            foreach (var argument in new[] { "/bin/sh", "-c", $"echo \"{Hint}\"; echo; exec \"${{SHELL:-/bin/sh}}\"" }) start.ArgumentList.Add(argument);
            return start;
        }
        return null;
    }

    private static string? FindOnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(dir => Path.Combine(dir, name)).FirstOrDefault(File.Exists);
}
