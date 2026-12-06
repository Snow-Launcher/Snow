using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Snow.Core.Auth;

public static class CallbackListener
{
    public static async Task<AuthCallback> WaitForCallbackAsync(Uri redirectUri, CancellationToken cancellationToken)
    {
        var listener = new TcpListener(IPAddress.Loopback, redirectUri.Port);
        listener.Start();
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);

                var requestLine = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) ?? string.Empty;
                var callback = AuthCallbackParser.Parse(requestLine, redirectUri.AbsolutePath);

                await WriteResponseAsync(stream, callback is not null, cancellationToken).ConfigureAwait(false);
                if (callback is not null)
                {
                    return callback;
                }
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task WriteResponseAsync(NetworkStream stream, bool success, CancellationToken cancellationToken)
    {
        var body = success
            ? "<html><body><p>Sign-in complete. You can close this tab.</p></body></html>"
            : "<html><body><p>Not found.</p></body></html>";
        var status = success ? "200 OK" : "404 Not Found";
        var response = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\n" +
                       $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";
        var bytes = Encoding.UTF8.GetBytes(response);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }
}
