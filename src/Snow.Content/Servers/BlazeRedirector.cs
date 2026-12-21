using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;

namespace Snow.Content.Servers;

internal static class BlazeRedirector
{
    private const string Thumbprint = "28E13397752F29176C2797D3039A389A871602E8B0705E4E87B3B652ED86BCCE";
    private const string Fire1Host = "gosredirector.ea.com";
    private const int Fire1Port = 42127;
    private static readonly Uri XmlRedirector = new("https://gosca.ea.com:44125/redirector/getServerInstance");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private static readonly Lazy<HttpClient> Shared = new(() =>
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            SslOptions =
            {
                EnabledSslProtocols = TlsBlazeStream.Md5SignedProtocols,
                RemoteCertificateValidationCallback = (_, certificate, _, _) => IsRedirector(certificate),
            },
        };
        return new HttpClient(handler) { Timeout = Timeout };
    });

    internal static HttpClient SharedClient => Shared.Value;

    internal static async Task<(string Host, int Port)> LookUpAsync(HttpClient redirector, string service, string game, CancellationToken cancellationToken)
    {
        try
        {
            var request = new XElement("serverinstancerequest",
                new XElement("name", service),
                new XElement("environment", "prod"),
                new XElement("platform", "Windows"),
                new XElement("connectionprofile", "standardSecure_v4"),
                new XElement("clientname", "Snow"),
                new XElement("clientversion", "1"),
                new XElement("clientskuid", "pc"),
                new XElement("clientlocale", 0x656e5553),
                new XElement("clienttype", "CLIENT_TYPE_GAMEPLAY_USER"));
            using var content = new StringContent(request.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/xml");
            using var response = await redirector.PostAsync(XmlRedirector, content, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ReadInstance(text) ?? throw new BlazeException($"EA's redirector named no {game} server.");
        }
        catch (HttpRequestException ex)
        {
            throw new BlazeException($"EA's redirector didn't answer ({ex.Message})", ex);
        }
    }

    internal static (string Host, int Port)? ReadInstance(string xml)
    {
        XElement root;
        try { root = XElement.Parse(xml); }
        catch (System.Xml.XmlException) { return null; }
        if (root.Name.LocalName != "serverinstanceinfo") return null;
        var value = root.Descendants("valu").FirstOrDefault();
        var host = (string?)value?.Element("hostname");
        if (string.IsNullOrEmpty(host) || !host.EndsWith(".ea.com", StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse((string?)value?.Element("port"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536
            ? (host, port) : null;
    }

    private static bool IsRedirector(X509Certificate? certificate) =>
        certificate is not null && string.Equals(Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())), Thumbprint, StringComparison.Ordinal);

    internal static async Task<(string Host, int Port)> Fire1LookUpAsync(string service, string title, string sdk, string version, string server, CancellationToken token)
    {
        try
        {
            await using var redirector = new Fire1Connection(await TlsBlazeStream.OpenAsync(Fire1Host, Fire1Port,
                TlsBlazeStream.Trusting(BlazeAuthority.Otg3, Fire1Host), TlsBlazeStream.Md5SignedProtocols, token).ConfigureAwait(false), "EA's redirector");
            var reply = await redirector.CallAsync(5, 1, new Heat2Writer().String("BSDK", sdk).String("CLNT", title).Int("CLTP", 0)
                .String("CSKU", "").String("CVER", version).String("DSDK", "8.14.0.0").String("ENV", "prod").Int("LOC", 0x656e5553)
                .String("NAME", service).String("PLAT", "Windows").String("PROF", "standardSecure_v3").ToArray(), token).ConfigureAwait(false);
            return ReadInstance(reply) ?? throw new BlazeException($"EA's redirector didn't say where {server} is.");
        }
        catch (Exception ex) when (ex is SocketException or AuthenticationException or IOException)
        {
            throw new BlazeException($"Couldn't reach EA's redirector ({ex.Message})", ex);
        }
    }

    internal static (string Host, int Port)? ReadInstance(Dictionary<string, object?> reply) =>
        reply.GetValueOrDefault("ADDR") is Dictionary<string, object?> address && address.Values.FirstOrDefault() is Dictionary<string, object?> value &&
        value.GetValueOrDefault("HOST") is string { Length: > 0 } host && value.GetValueOrDefault("PORT") is long port and > 0 and <= 65535
            ? (host, (int)port) : null;
}
