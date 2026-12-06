using System.Text;

namespace Snow.Core.Platform;

public static class WindowsCommandLine
{
    public static IReadOnlyList<string> Split(string commandLine)
    {
        var arguments = new List<string>();
        var i = 0;
        while (true)
        {
            while (i < commandLine.Length && commandLine[i] is ' ' or '\t') i++;
            if (i >= commandLine.Length) return arguments;
            arguments.Add(NextArgument(commandLine, ref i));
        }
    }

    private static string NextArgument(string commandLine, ref int i)
    {
        var argument = new StringBuilder();
        var inQuotes = false;
        while (i < commandLine.Length)
        {
            var backslashes = 0;
            while (i < commandLine.Length && commandLine[i] == '\\') { backslashes++; i++; }
            if (backslashes > 0)
            {
                if (i < commandLine.Length && commandLine[i] == '"')
                {
                    argument.Append('\\', backslashes / 2);
                    if (backslashes % 2 == 1) { argument.Append('"'); i++; }
                }
                else argument.Append('\\', backslashes);
                continue;
            }
            var c = commandLine[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < commandLine.Length && commandLine[i + 1] == '"') { argument.Append('"'); i += 2; continue; }
                inQuotes = !inQuotes;
                i++;
                continue;
            }
            if (!inQuotes && c is ' ' or '\t') break;
            argument.Append(c);
            i++;
        }
        return argument.ToString();
    }
}
