using System.Security.Cryptography;
using System.Text;

namespace Snow.LocalServer.Lsx;

internal static class LsxCipher
{
    private const int KeyLength = 16;

    private static readonly byte[] Fixed = [.. Enumerable.Range(0, KeyLength).Select(i => (byte)i)];

    public static byte[] StaticKey => (byte[])Fixed.Clone();

    public static byte[] MakeKey(ushort seed)
    {
        if (seed == 0) return StaticKey;

        var warmUp = new LegacyRand(7);
        var generator = new LegacyRand((uint)(warmUp.Next() + seed));
        var key = new byte[KeyLength];
        for (var i = 0; i < key.Length; i++) key[i] = (byte)generator.Next();
        return key;
    }

    public static string NewChallengeKey() => ToHex(RandomNumberGenerator.GetBytes(KeyLength));

    public static string ChallengeAnswer(string challenge) =>
        ToHex(Transform(Encoding.ASCII.GetBytes(challenge), Fixed, encrypt: true));

    public static bool Check(string answer, string challenge) =>
        string.Equals(Decrypt(answer, Fixed), challenge, StringComparison.Ordinal);

    public static string Encrypt(string? text, byte[] key)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return ToHex(Transform(Encoding.UTF8.GetBytes(text), key, encrypt: true));
    }

    public static string Decrypt(string? hex, byte[] key)
    {
        if (string.IsNullOrWhiteSpace(hex)) return string.Empty;
        try
        {
            return Encoding.UTF8.GetString(Transform(ParseHex(hex), key, encrypt: false));
        }
        catch (CryptographicException)
        {
            return string.Empty;
        }
    }

    public static string ToHex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    public static byte[] ParseHex(string text)
    {
        var digits = new StringBuilder(text.Length);
        foreach (var c in text)
            if (char.IsAsciiHexDigit(c)) digits.Append(c);
        return digits.Length % 2 == 0 ? Convert.FromHexString(digits.ToString()) : [];
    }

    private static byte[] Transform(byte[] input, byte[] key, bool encrypt)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return encrypt
            ? aes.EncryptEcb(input, PaddingMode.PKCS7)
            : aes.DecryptEcb(input, PaddingMode.PKCS7);
    }
}

internal sealed class LegacyRand(uint seed)
{
    private uint _state = seed;

    public int Next()
    {
        _state = unchecked(_state * 214013u + 2531011u);
        return (int)((_state >> 16) & 0xFFFF);
    }
}
