using System.IO.Pipes;
using System.Text.Json;

namespace Snow.App;

public sealed record HostCommand(
    string Kind, string? Game = null, string? Server = null, string? Password = null, string Role = "soldier",
    string? FriendPersonaId = null, string? Dir = null, string? Args = null, bool Spectate = false, bool UseLsx = false,
    string? CoopMission = null, string Difficulty = "NORMAL",
    string? Job = null, IReadOnlyList<string>? Languages = null, bool AllLanguages = false, bool Verify = false, string? Filter = null,
    string? Profile = null, bool Interactive = false, bool WithDlcs = false, bool FromSteam = false, string? Build = null)
{
    public const string QueueBuild = "queue-build";
}

public interface IAskingReporter : IReporter
{
    bool CanAsk { get; }

    Task<string?> AskAsync(string question, IReadOnlyList<string> choices, CancellationToken cancellationToken);
}

public interface IProgressReporter : IReporter
{
    void Progress(Snow.Content.Download.DownloadStats stats);
}

public static class HostControl
{
    private static string PipeName => $"snow-host-{Environment.UserName}";

    public static async Task ServeAsync(Func<HostCommand, IReporter, CancellationToken, Task<int>> run, IReporter hostReporter, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { if (pipe is not null) await pipe.DisposeAsync().ConfigureAwait(false); return; }
            catch (IOException ex)
            {
                if (pipe is not null) await pipe.DisposeAsync().ConfigureAwait(false);
                hostReporter.Warn($"Control channel: {ex.Message}");
                await Task.Delay(1000, stop).ConfigureAwait(false);
                continue;
            }
            _ = HandleAsync(pipe, run, hostReporter, stop);
        }
    }

    private static async Task HandleAsync(NamedPipeServerStream pipe, Func<HostCommand, IReporter, CancellationToken, Task<int>> run,
        IReporter hostReporter, CancellationToken stop)
    {
        await using var connection = pipe;
        using var reader = new StreamReader(pipe);
        var writer = new StreamWriter(pipe) { AutoFlush = true };
        try
        {
            var line = await reader.ReadLineAsync(stop).ConfigureAwait(false);
            var command = line is null ? null : JsonSerializer.Deserialize<HostCommand>(line);
            if (command is null) return;

            using var job = CancellationTokenSource.CreateLinkedTokenSource(stop);
            var reporter = new PipeReporter(writer, hostReporter, command.Interactive);
            _ = Task.Run(async () =>
            {
                try
                {
                    while (await reader.ReadLineAsync(job.Token).ConfigureAwait(false) is { } answer)
                        if (answer.StartsWith("A ", StringComparison.Ordinal)) reporter.Answered(answer[2..]);
                }
                catch { }
                reporter.Answered(null);
                try { job.Cancel(); }
                catch (ObjectDisposedException) { }
            }, CancellationToken.None);

            int code;
            try { code = await run(command, reporter, job.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { code = 130; }
            catch (Exception ex) { reporter.Warn(ex.Message); code = 1; }
            await writer.WriteLineAsync($"X {code}").ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or JsonException or OperationCanceledException) { }
    }

    public static async Task<bool> IsRunningAsync(CancellationToken cancellationToken = default)
    {
        await using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { await pipe.ConnectAsync(300, cancellationToken).ConfigureAwait(false); return true; }
        catch (Exception ex) when (ex is TimeoutException or IOException) { return false; }
        catch (UnauthorizedAccessException) { return true; }
    }

    public static Task<int?> TryRunAsync(HostCommand command, IReporter reporter, CancellationToken cancellationToken = default) =>
        TryRunAsync(command, reporter, null, cancellationToken);

    public static async Task<int?> TryRunAsync(HostCommand command, IReporter reporter, IProgress<Snow.Content.Download.DownloadStats>? progress,
        CancellationToken cancellationToken = default)
    {
        var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try { await pipe.ConnectAsync(300, cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (ex is TimeoutException or IOException) { await pipe.DisposeAsync().ConfigureAwait(false); return null; }
        catch (UnauthorizedAccessException)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            reporter.Warn("The running Snow is running as administrator; run this as administrator too, or start that one without.");
            return 1;
        }

        await using (pipe)
        {
            using var reader = new StreamReader(pipe);
            var writer = new StreamWriter(pipe) { AutoFlush = true };
            command = command with { Interactive = !Console.IsInputRedirected && !Console.IsOutputRedirected };
            await writer.WriteLineAsync(JsonSerializer.Serialize(command)).ConfigureAwait(false);
            reporter.Info("(handed to the running Snow)");
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                if (line.StartsWith("X ", StringComparison.Ordinal) && int.TryParse(line[2..], out var code)) return code;
                if (line.StartsWith("P ", StringComparison.Ordinal))
                {
                    if (progress is not null && line[2..].Split('|', 5) is [var f, var ft, var b, var bt, var name] &&
                        int.TryParse(f, out var fi) && int.TryParse(ft, out var fti) && long.TryParse(b, out var bi) && long.TryParse(bt, out var bti))
                        progress.Report(new Snow.Content.Download.DownloadStats(fi, fti, bi, bti, name, false));
                    continue;
                }
                if (line.StartsWith("Q ", StringComparison.Ordinal))
                {
                    var answer = await AnswerAsync(line[2..], cancellationToken).ConfigureAwait(false);
                    await writer.WriteLineAsync("A " + (answer ?? "")).ConfigureAwait(false);
                    continue;
                }
                if (line.StartsWith("W ", StringComparison.Ordinal)) reporter.Warn(line[2..]);
                else if (line.StartsWith("I ", StringComparison.Ordinal)) reporter.Info(line[2..]);
            }
            return 1;
        }
    }

    private sealed record Question(string Text, List<string> Choices);

    private static async Task<string?> AnswerAsync(string json, CancellationToken cancellationToken)
    {
        Question? q;
        try { q = JsonSerializer.Deserialize<Question>(json); } catch (JsonException) { return null; }
        if (q is null || q.Choices.Count == 0) return null;
        Console.WriteLine();
        Console.WriteLine(q.Text);
        Console.Write(string.Join("  ", q.Choices.Select((c, i) => $"[{i + 1}] {c}")) + ": ");
        var line = (await Task.Run(Console.ReadLine, cancellationToken).ConfigureAwait(false))?.Trim();
        if (string.IsNullOrEmpty(line)) return null;
        if (int.TryParse(line, out var n) && n >= 1 && n <= q.Choices.Count) return q.Choices[n - 1];
        return q.Choices.FirstOrDefault(c => c.StartsWith(line, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class PipeReporter(StreamWriter writer, IReporter host, bool interactive) : IProgressReporter, IAskingReporter
    {
        private readonly object _gate = new();
        private TaskCompletionSource<string?>? _pending;

        public bool CanAsk => interactive;

        public async Task<string?> AskAsync(string question, IReadOnlyList<string> choices, CancellationToken cancellationToken)
        {
            if (!interactive) return null;
            var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate) _pending = pending;
            Write("Q " + JsonSerializer.Serialize(new Question(question, choices.ToList())), raw: true);
            using (cancellationToken.Register(() => pending.TrySetResult(null)))
                return await pending.Task.ConfigureAwait(false);
        }

        public void Answered(string? answer)
        {
            TaskCompletionSource<string?>? pending;
            lock (_gate) { pending = _pending; _pending = null; }
            pending?.TrySetResult(string.IsNullOrEmpty(answer) ? null : answer);
        }

        public void Info(string message) { host.Info(message); Write("I " + message); }
        public void Warn(string message) { host.Warn(message); Write("W " + message); }
        public void Progress(Snow.Content.Download.DownloadStats s) =>
            Write(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"P {s.FilesDone}|{s.FilesTotal}|{s.BytesDone}|{s.BytesTotal}|{s.CurrentFile}"));
        private void Write(string line, bool raw = false)
        {
            lock (_gate)
            {
                try { writer.WriteLine(raw ? line : line.Replace('\n', ' ')); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
            }
        }
    }
}
