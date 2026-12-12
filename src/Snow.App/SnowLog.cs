using System.Globalization;
using System.Text.RegularExpressions;

namespace Snow.App;

public sealed partial class SnowLog(string folder, long maxBytes = 1_000_000)
{
    private const string Hidden = "<hidden>";
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private readonly Lock _gate = new();
    private bool _started;

    public const string FileName = "snow.log";

    public const string OlderFileName = "snow.old.log";

    private string File_ => Path.Combine(folder, FileName);

    public void Write(DateTime at, bool warning, string message)
    {
        var line = $"{Stamp(at)} {(warning ? "!" : " ")} {Clean(message)}{Environment.NewLine}";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(folder);
                if (new FileInfo(File_) is { Exists: true } file && file.Length > maxBytes) File.Move(File_, Path.Combine(folder, OlderFileName), overwrite: true);
                if (!_started) line = $"{Environment.NewLine}--- {Stamp(at)} Snow {SelfUpdate.InformationalText}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription} ---{Environment.NewLine}{line}";
                File.AppendAllText(File_, line);
                _started = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static string Clean(string message)
    {
        var text = SecretValue().Replace(message, "$1" + Hidden);
        text = LongToken().Replace(text, Hidden);
        text = Email().Replace(text, Hidden);
        return Home.Length > 3 ? text.Replace(Home, "~", StringComparison.OrdinalIgnoreCase) : text;
    }

    private static string Stamp(DateTime at) => at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"((?:\b\w*(?:token|code|password|secret|ticket|signature)=)|(?:-\w*(?:token|authcode|password|ticket)\s+)|(?:\bBearer\s+))[^\s&""']+", RegexOptions.IgnoreCase)]
    private static partial Regex SecretValue();

    [GeneratedRegex(@"[A-Za-z0-9+_\-.=%]{48,}")]
    private static partial Regex LongToken();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")]
    private static partial Regex Email();
}
