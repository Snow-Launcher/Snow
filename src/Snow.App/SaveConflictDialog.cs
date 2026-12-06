using System.Diagnostics;
using System.Globalization;

namespace Snow.App;

public enum SaveChoice { NotNow, Cloud, Local }

public sealed record SaveConflict(string GameName, int Files, DateTimeOffset? LocalTime, DateTimeOffset? CloudTime)
{
    public string Question =>
        $"Your {GameName} saves on this PC and in the cloud are different.\n\n" +
        $"This PC: {When(LocalTime)}\nCloud: {When(CloudTime)}\n\n" +
        "Which do you want to keep? The other is backed up.";

    private static string When(DateTimeOffset? t) =>
        t is { } v ? v.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture) : "unknown";
}

public static class SaveConflictDialog
{
    private static readonly TimeSpan Wait = TimeSpan.FromMinutes(2);

    public static Task<SaveChoice> AskAsync(SaveConflict conflict, CancellationToken cancellationToken) =>
        OperatingSystem.IsWindows() ? AskWindowsAsync(conflict, cancellationToken) : AskLinuxAsync(conflict, cancellationToken);

    public static async Task<SaveChoice> AskHereAsync(SaveConflict conflict, CancellationToken cancellationToken)
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected) return SaveChoice.NotNow;
        Console.WriteLine();
        Console.WriteLine(conflict.Question);
        Console.Write("[1] Cloud  [2] This PC  [3] Not now: ");
        var line = await Task.Run(Console.ReadLine, cancellationToken).WaitAsync(Wait, cancellationToken).ConfigureAwait(false);
        return line?.Trim().ToLowerInvariant() switch
        {
            "1" or "c" or "cloud" => SaveChoice.Cloud,
            "2" or "p" or "pc" or "l" or "local" or "this pc" => SaveChoice.Local,
            _ => SaveChoice.NotNow,
        };
    }

    private static async Task<SaveChoice> AskLinuxAsync(SaveConflict conflict, CancellationToken cancellationToken)
    {
        var zenity = await RunAsync("zenity", new[]
        {
            "--question", "--title", $"Snow · {conflict.GameName}", "--text", conflict.Question, "--no-wrap",
            "--ok-label", "Cloud", "--cancel-label", "Not now", "--extra-button", "This PC",
            "--timeout", ((int)Wait.TotalSeconds).ToString(CultureInfo.InvariantCulture),
        }, cancellationToken).ConfigureAwait(false);
        if (zenity is { } z)
            return z.Exit == 0 ? SaveChoice.Cloud : z.Output.Trim() == "This PC" ? SaveChoice.Local : SaveChoice.NotNow;

        var kdialog = await RunAsync("kdialog", new[]
        {
            "--title", $"Snow · {conflict.GameName}", "--yesnocancel", conflict.Question,
            "--yes-label", "Cloud", "--no-label", "This PC", "--cancel-label", "Not now",
        }, cancellationToken).ConfigureAwait(false);
        return kdialog?.Exit switch { 0 => SaveChoice.Cloud, 1 => SaveChoice.Local, _ => SaveChoice.NotNow };
    }

    private static async Task<SaveChoice> AskWindowsAsync(SaveConflict conflict, CancellationToken cancellationToken)
    {
        const string script = """
            Add-Type -AssemblyName System.Windows.Forms
            $f = New-Object Windows.Forms.Form
            $f.Text = $env:SNOW_ASK_TITLE; $f.StartPosition = 'CenterScreen'; $f.TopMost = $true
            $f.FormBorderStyle = 'FixedDialog'; $f.MaximizeBox = $false; $f.MinimizeBox = $false; $f.AutoSize = $true; $f.Padding = 12
            $l = New-Object Windows.Forms.Label; $l.Text = $env:SNOW_ASK_TEXT; $l.AutoSize = $true; $l.Location = '12,12'
            $f.Controls.Add($l)
            $y = $l.PreferredHeight + 28; $x = 12
            foreach ($b in @(@('Cloud','cloud'), @('This PC','local'), @('Not now','later'))) {
              $btn = New-Object Windows.Forms.Button; $btn.Text = $b[0]; $btn.Tag = $b[1]; $btn.AutoSize = $true
              $btn.Location = "$x,$y"; $x += 110
              $btn.Add_Click({ param($s) $f.Tag = $s.Tag; $f.Close() })
              $f.Controls.Add($btn)
            }
            $t = New-Object Windows.Forms.Timer; $t.Interval = 120000; $t.Add_Tick({ $f.Close() }); $t.Start()
            [void]$f.ShowDialog(); if ($f.Tag) { $f.Tag } else { 'later' }
            """;
        var result = await RunAsync("powershell.exe", new[] { "-NoProfile", "-NonInteractive", "-Command", script }, cancellationToken,
            new Dictionary<string, string> { ["SNOW_ASK_TITLE"] = $"Snow · {conflict.GameName}", ["SNOW_ASK_TEXT"] = conflict.Question }).ConfigureAwait(false);
        return result?.Output.Trim() switch { "cloud" => SaveChoice.Cloud, "local" => SaveChoice.Local, _ => SaveChoice.NotNow };
    }

    private static async Task<(int Exit, string Output)?> RunAsync(string file, IEnumerable<string> args, CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? env = null)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        foreach (var (k, v) in env ?? new Dictionary<string, string>()) start.Environment[k] = v;
        try
        {
            using var process = Process.Start(start);
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Wait + TimeSpan.FromSeconds(10));
            try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { try { process.Kill(); } catch (InvalidOperationException) { } return (-1, ""); }
            return (process.ExitCode, await output.ConfigureAwait(false));
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }
}
