using System.Diagnostics.CodeAnalysis;
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Snow.Content.Servers;

[SuppressMessage("Security", "CA5351", Justification = "EA's OTG3 certificates are MD5-signed; see ADR 0149.")]
[SuppressMessage("Security", "CA5350", Justification = "EA's OTG3 and GOS 2013 certificates are SHA-1-signed; see ADR 0149 and 0150.")]
internal sealed class BlazeAuthority
{
    public static readonly BlazeAuthority Otg3 = new(
        "knWhWwgCQLibQC/VnHHEUVhx2PAtk3/TDIscffkqBIbxkNExCsvY1BQSkDs1agZRSUzFde4KRimA8NU6Ubpdahk3M0NoJS3+35UmNnxDZPFWFw7xZ9VpVCD7OlWTXdSXvDrVj9JExZr/zQwx252UfKZmZvtLp174ZE4osaa4c5U=",
        3);

    public static readonly BlazeAuthority Gos2013 = new(
        "yTansuhC2oDVAIke5vK6D+G5lFEPygVJnp2kv58DFsnXt26QnJDWF4T/ZgE+X4xeRXtZYEG3NET/QEY21TFt4qVMTCucuC0m8db8nAPFIo3scFZGwNtmzsQK7zz180m0ndp67zELHqMgRSvFx/kx9Gz/W2iThNGpKNe8QSWNwZdHO66f9qDbE2paOs1s1gcESLG2Y9WQbjgtXK02vkmG+uY7wOtRy4DJ5mo7pnOfWVJkzq1qLkkRP3Z/V2G6gejti+zxj4u4drqZnYe3x/8honLYYNLTG+24+ntvyojk6uD5oeoAjaScDRfScEkGQ26BuGebWRDnK/ALvmHW08xMnQ==",
        65537);

    private static readonly (string Oid, byte[] Prefix, Func<byte[], byte[]> Hash)[] Algorithms =
    [
        ("1.2.840.113549.1.1.4", Convert.FromHexString("3020300c06082a864886f70d020505000410"), MD5.HashData),
        ("1.2.840.113549.1.1.5", Convert.FromHexString("3021300906052b0e03021a05000414"), SHA1.HashData),
        ("1.2.840.113549.1.1.11", Convert.FromHexString("3031300d060960864801650304020105000420"), SHA256.HashData),
    ];

    private readonly BigInteger _modulus;
    private readonly BigInteger _exponent;

    private BlazeAuthority(string modulus, int exponent)
    {
        _modulus = new BigInteger(Convert.FromBase64String(modulus), isUnsigned: true, isBigEndian: true);
        _exponent = exponent;
    }

    public bool Trusts(X509Certificate2 certificate, string host, DateTimeOffset now) =>
        now >= certificate.NotBefore && now <= certificate.NotAfter && certificate.MatchesHostname(host, allowWildcards: true, allowCommonName: true)
        && Signed(certificate.RawData);

    internal bool Signed(byte[] der)
    {
        try
        {
            var outer = new AsnReader(der, AsnEncodingRules.DER).ReadSequence();
            var signed = outer.ReadEncodedValue().ToArray();
            var oid = outer.ReadSequence().ReadObjectIdentifier();
            var signature = outer.ReadBitString(out _);
            if (Array.Find(Algorithms, a => a.Oid == oid) is not { Prefix: not null } algorithm) return false;
            var size = (int)((_modulus.GetBitLength() + 7) / 8);
            if (signature.Length != size) return false;
            var block = BigInteger.ModPow(new BigInteger(signature, isUnsigned: true, isBigEndian: true), _exponent, _modulus).ToByteArray(isUnsigned: true, isBigEndian: true);
            var expected = new byte[size];
            var digest = algorithm.Hash(signed);
            var info = algorithm.Prefix.Length + digest.Length;
            expected[1] = 1;
            expected.AsSpan(2, size - info - 3).Fill(0xff);
            algorithm.Prefix.CopyTo(expected, size - info);
            digest.CopyTo(expected, size - digest.Length);
            var padded = new byte[size];
            block.CopyTo(padded, size - block.Length);
            return CryptographicOperations.FixedTimeEquals(padded, expected);
        }
        catch (AsnContentException)
        {
            return false;
        }
    }
}
