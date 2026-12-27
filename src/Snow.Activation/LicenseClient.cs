using System.Diagnostics;
using System.Security.Cryptography;
using Snow.Core.Net;

namespace Snow.Activation;

public enum OoaState
{
    Disabled,
    SignatureEncoded,
    SignatureDecoded,
}

public static partial class LicenseClient
{
    private const string Endpoint = "https://proxy.novafusion.ea.com/licenses";

    private static readonly string[] ActivationFiles = ["activation.dll", "awc.dll", "activation.exe"];
    private const int CoreSearchDepth = 3;

    public static string? FindCore(string installDir)
    {
        var root = Snow.Core.Platform.HostPath.Combine(installDir, "Core");
        if (Directory.Exists(root)) return root;
        return FindNestedCore(installDir, CoreSearchDepth);
    }

    private static string? FindNestedCore(string dir, int depth)
    {
        if (depth == 0) return null;
        IEnumerable<string> children;
        try { children = Directory.EnumerateDirectories(dir).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        foreach (var child in children)
            if (string.Equals(Path.GetFileName(child), "Core", StringComparison.OrdinalIgnoreCase) &&
                HasActivationFile(child))
                return child;
        foreach (var child in children)
            if (FindNestedCore(child, depth - 1) is { } found) return found;
        return null;
    }

    private static bool HasActivationFile(string dir)
    {
        try { return Directory.EnumerateFiles(dir).Any(f => ActivationFiles.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    public static OoaState DetectState(string installDir)
    {
        if (FindCore(installDir) is not { } core) return OoaState.Disabled;
        return File.Exists(Snow.Core.Platform.HostPath.Combine(core, "activation.exe"))
            ? OoaState.SignatureEncoded
            : OoaState.SignatureDecoded;
    }

    public static uint DetectVersion(string installDir)
    {
        if (FindCore(installDir) is not { } core) return 1;
        var dll = Snow.Core.Platform.HostPath.Combine(core, "activation.dll");
        if (!File.Exists(dll)) dll = Snow.Core.Platform.HostPath.Combine(core, "awc.dll");
        if (!File.Exists(dll)) return 1;

        var info = FileVersionInfo.GetVersionInfo(dll);
        int major = info.ProductMajorPart, minor = info.ProductMinorPart, patch = info.ProductBuildPart;
        if (major == 0 && minor == 0 && patch == 0 && ReadPeProductVersion(dll) is { } pe)
            (major, minor, patch) = pe;
        if (major >= 5) return 4;
        if (major == 4 && (minor > 7 || (minor == 7 && patch >= 6))) return 3;
        if (major == 4 && minor == 7) return 2;
        if (major == 4) return 1;
        return 0;
    }

    public static (int Major, int Minor, int Build)? ReadPeProductVersion(string path)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        ReadOnlySpan<byte> signature = stackalloc byte[] { 0xBD, 0x04, 0xEF, 0xFE };
        var at = bytes.AsSpan().IndexOf(signature);
        if (at < 0 || at + 24 > bytes.Length) return null;
        var ms = BitConverter.ToUInt32(bytes, at + 16);
        var ls = BitConverter.ToUInt32(bytes, at + 20);
        return ((int)(ms >> 16), (int)(ms & 0xFFFF), (int)(ls >> 16));
    }

    public static async Task<(string Signature, byte[] Body)> RequestLicenseAsync(
        string contentId, string machineHash, string accessToken, CancellationToken cancellationToken)
    {
        var nonce = RandomNonce();
        var url = $"{Endpoint}?contentId={Uri.EscapeDataString(contentId)}" +
                  $"&machineHash={Uri.EscapeDataString(machineHash)}" +
                  $"&nonce={nonce}" +
                  $"&ea_eadmtoken={Uri.EscapeDataString(accessToken)}";

        using var http = SnowHttp.Create();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("X-Requester-Id", "Origin Online Activation");
        request.Headers.TryAddWithoutValidation("User-Agent", "EACTransaction");

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(DescribeRefusal((int)response.StatusCode, body, accessToken));
        }

        var signature = response.Headers.TryGetValues("x-signature", out var values)
            ? values.FirstOrDefault()
            : null;
        if (string.IsNullOrEmpty(signature))
        {
            throw new InvalidOperationException("License response was missing the x-signature header.");
        }
        return (signature, body);
    }

    public static async Task<string> RequestGameTokenAsync(
        string contentId, string machineHash, string accessToken,
        string requestToken, string requestType, CancellationToken cancellationToken)
    {
        var nonce = RandomNonce();
        var url = $"{Endpoint}?contentId={Uri.EscapeDataString(contentId)}" +
                  $"&machineHash={Uri.EscapeDataString(machineHash)}" +
                  $"&nonce={nonce}" +
                  $"&ea_eadmtoken={Uri.EscapeDataString(accessToken)}" +
                  $"&requestToken={Uri.EscapeDataString(requestToken)}" +
                  $"&requestType={Uri.EscapeDataString(requestType)}";

        using var http = SnowHttp.Create();
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("X-Requester-Id", "Origin Online Activation");
        request.Headers.TryAddWithoutValidation("User-Agent", "EACTransaction");

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(DescribeRefusal((int)response.StatusCode, body, accessToken, requestToken));
        }

        var xml = System.Text.Encoding.UTF8.GetString(OoaCrypto.Decrypt(body));
        try
        {
            var token = System.Xml.Linq.XDocument.Parse(xml).Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "GameToken")?.Value;
            return token ?? string.Empty;
        }
        catch (System.Xml.XmlException)
        {
            return string.Empty;
        }
    }

    internal static string DescribeRefusal(int status, byte[] body, params string[] secrets)
    {
        var text = System.Text.Encoding.UTF8.GetString(body);
        if (text.Any(c => c == '\uFFFD' || (char.IsControl(c) && !char.IsWhiteSpace(c)))) text = "";
        foreach (var secret in secrets.Where(s => s.Length > 0))
            text = text.Replace(secret, Redacted, StringComparison.Ordinal).Replace(Uri.EscapeDataString(secret), Redacted, StringComparison.OrdinalIgnoreCase);
        text = LongToken().Replace(text, Redacted);
        text = Whitespace().Replace(text, " ").Trim();
        if (text.Length > LongestReason) text = text[..LongestReason] + "...";
        return text.Length == 0 ? $"License server returned HTTP {status}." : $"License server returned HTTP {status}: {text}";
    }

    private const string Redacted = "[redacted]";
    private const int LongestReason = 300;

    [System.Text.RegularExpressions.GeneratedRegex(@"[A-Za-z0-9+/_\-.=%]{40,}")]
    private static partial System.Text.RegularExpressions.Regex LongToken();

    [System.Text.RegularExpressions.GeneratedRegex(@"\s+")]
    private static partial System.Text.RegularExpressions.Regex Whitespace();

    private static string RandomNonce()
    {
        var bytes = new byte[4];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
