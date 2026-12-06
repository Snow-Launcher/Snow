using System.Security.Cryptography;

namespace Snow.Activation;

public static class OoaCrypto
{
    public static readonly byte[] Key =
    {
        65, 50, 114, 45, 208, 130, 239, 176, 220, 100, 87, 197, 118, 104, 202, 9,
    };

    private static readonly byte[] ZeroIv = new byte[16];

    public const int SignatureRegion = 65;

    public static byte[] Decrypt(ReadOnlySpan<byte> ciphertext)
    {
        using var aes = Aes.Create();
        aes.Key = Key;
        aes.IV = ZeroIv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        var buffer = ciphertext.ToArray();
        return decryptor.TransformFinalBlock(buffer, 0, buffer.Length);
    }

    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext)
    {
        using var aes = Aes.Create();
        aes.Key = Key;
        aes.IV = ZeroIv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var encryptor = aes.CreateEncryptor();
        var buffer = plaintext.ToArray();
        return encryptor.TransformFinalBlock(buffer, 0, buffer.Length);
    }
}
