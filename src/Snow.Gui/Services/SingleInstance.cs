using Snow.Gui.ViewModels;
using System.IO.Pipes;

namespace Snow.Gui.Services;

public sealed class SingleInstance : IDisposable
{
    private static string PipeName => $"snow-app-{Environment.UserName}";

    private readonly CancellationTokenSource _stop = new();

    private SingleInstance() => UiTask.Run(ListenAsync(_stop.Token));

    public event Action? ShowRequested;

    public event Action<string>? LinkRequested;

    private const string LinkPrefix = "link ";

    public static SingleInstance? Claim(bool showWindow, string? link = null)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(300);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(link is not null ? LinkPrefix + link : showWindow ? "show" : "tray");
            return null;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException) { return new SingleInstance(); }
    }

    private async Task ListenAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(stop).ConfigureAwait(false);
                using var reader = new StreamReader(server);
                var message = await reader.ReadLineAsync(stop).ConfigureAwait(false);
                if (message == "show") ShowRequested?.Invoke();
                else if (message is not null && message.StartsWith(LinkPrefix, StringComparison.Ordinal)) LinkRequested?.Invoke(message[LinkPrefix.Length..]);
            }
            catch (OperationCanceledException) { return; }
            catch (IOException) { await Task.Delay(200, stop).ConfigureAwait(false); }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
