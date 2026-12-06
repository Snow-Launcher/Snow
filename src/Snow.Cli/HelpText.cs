using System.Text;

namespace Snow.Cli;

internal static class HelpText
{
    private const int Column = 43;

    private static readonly string[] HelpFlags = ["-h", "--help", "-help", "--h", "-?", "/?"];

    public static bool IsHelpFlag(string arg) => HelpFlags.Contains(arg, StringComparer.OrdinalIgnoreCase);

    public static string Overview
    {
        get
        {
            var text = new StringBuilder();
            text.AppendLine("Usage: snow <command> [options]");
            text.AppendLine("A game is bf3, bf4 or bfh, or any owned game's name; most commands default to bf3.");
            text.AppendLine("One command's options: snow <command> --help");
            foreach (var section in CommandTable.Sections)
            {
                if (section == "Linux" && OperatingSystem.IsWindows()) continue;
                if (section == "Debug") continue;
                var commands = CommandTable.All.Where(c => c.Listed && c.Section == section).ToList();
                if (commands.Count == 0) continue;
                text.AppendLine();
                text.AppendLine(section);
                foreach (var line in commands.SelectMany(c => c.Usage)) Append(text, "  ", line, Column);
            }
            text.AppendLine();
            text.AppendLine("Developer tools: snow debug");
            return text.ToString().TrimEnd();
        }
    }

    public static string? For(string group)
    {
        var commands = CommandTable.Group(group);
        if (commands.Count == 0) return null;
        var usage = commands.SelectMany(c => c.Usage).Select(l => l with { Usage = "snow " + l.Usage }).ToList();
        var options = commands.SelectMany(c => c.Options).Distinct().ToList();
        var text = new StringBuilder();
        text.AppendLine("Usage:");
        var width = Math.Min(Column + 5, usage.Max(l => l.Usage.Length) + 2);
        foreach (var line in usage) Append(text, "  ", line, width);
        if (options.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Options:");
            var optionWidth = Math.Min(Column, options.Max(l => l.Usage.Length) + 2);
            foreach (var line in options) Append(text, "  ", line, optionWidth);
        }
        return text.ToString().TrimEnd();
    }

    public static int Print(string[] words)
    {
        if (words.Length == 0)
        {
            Console.WriteLine(Overview);
            return 0;
        }
        var group = CommandTable.Find(words)?.Command.Group ?? words[0];
        if (For(group) is not { } help)
        {
            Console.Error.WriteLine($"Unknown command: {words[0]}. See: snow --help");
            return 2;
        }
        Console.WriteLine(help);
        return 0;
    }

    private static void Append(StringBuilder text, string indent, HelpLine line, int width)
    {
        var lines = line.Text.Split('\n');
        var pad = new string(' ', indent.Length + width);
        if (line.Usage.Length + 1 >= width)
        {
            text.Append(indent).AppendLine(line.Usage);
            text.Append(pad).AppendLine(lines[0]);
        }
        else text.Append(indent).Append(line.Usage.PadRight(width)).AppendLine(lines[0]);
        foreach (var more in lines.Skip(1)) text.Append(pad).AppendLine(more);
    }
}
