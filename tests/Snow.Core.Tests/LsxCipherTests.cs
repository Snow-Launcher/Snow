using Snow.LocalServer.Lsx;
using Xunit;

namespace Snow.Core.Tests;

public sealed class LsxCipherTests
{
    private const string Plain = "<LSX><Request recipient=\"EbisuSDK\" id=\"1\"><GetConfig version=\"\"/></Request></LSX>";

    private const string PlainUnderKey1234 =
        "e35b4926da6450b82b6c139a60e67ef697b78275125163980b6395d67917ac9d85d34bba8c7b0e1ad34a6ed577b7a71d554a3568b18857bd4fef1978fd5f64ecec2b568ae031b30b14fc609505df39510672fbe4a0c7a7082324af7178b373ac";

    [Theory]
    [InlineData(0, "000102030405060708090a0b0c0d0e0f")]
    [InlineData(1, "f148705aa616792ab9980b6f3969e342")]
    [InlineData(2, "f4453959f16da2bb3894779bb30b93fc")]
    [InlineData(7, "04332256661e6c8fb67f93781a37049f")]
    [InlineData(1234, "abf98c0cd5d04d383f00ab950a3d5b8c")]
    [InlineData(48879, "70281d531f65c57c7ff15d3fd6468686")]
    [InlineData(65535, "e758c5ac1e429daad6493808709d180f")]
    public void Session_keys_follow_the_seed(int seed, string expected) =>
        Assert.Equal(expected, LsxCipher.ToHex(LsxCipher.MakeKey((ushort)seed)));

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef", "281567ab2f4cf0d73d3198225b8b8393281567ab2f4cf0d73d3198225b8b8393954f64f2e4e86e9eee82d20216684899")]
    [InlineData("hello", "5d8749e2af7531b2bf6661e9e5daf012")]
    public void Challenge_answers_match_the_protocol(string challenge, string expected)
    {
        Assert.Equal(expected, LsxCipher.ChallengeAnswer(challenge));
        Assert.True(LsxCipher.Check(expected, challenge));
    }

    [Fact]
    public void A_wrong_answer_fails_the_check() =>
        Assert.False(LsxCipher.Check(LsxCipher.ChallengeAnswer("hello"), "hello!"));

    [Fact]
    public void Frames_encrypt_and_decrypt_under_a_session_key()
    {
        var key = LsxCipher.MakeKey(1234);
        Assert.Equal(PlainUnderKey1234, LsxCipher.Encrypt(Plain, key));
        Assert.Equal(Plain, LsxCipher.Decrypt(PlainUnderKey1234, key));
    }

    [Fact]
    public void Text_is_encrypted_as_utf8() =>
        Assert.Equal("c9d636477780290f7631230e563e8b55", LsxCipher.Encrypt("äöü€", LsxCipher.MakeKey(0)));

    [Theory]
    [InlineData("not hex zz")]
    [InlineData("abc")]
    [InlineData("00112233445566778899AABBCCDDEEFF")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Undecryptable_input_gives_empty_text(string? hex) =>
        Assert.Equal("", LsxCipher.Decrypt(hex, LsxCipher.MakeKey(1234)));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public void Blank_text_encrypts_to_nothing(string? text) =>
        Assert.Equal("", LsxCipher.Encrypt(text, LsxCipher.MakeKey(1234)));

    [Fact]
    public void Hex_parsing_skips_junk_and_rejects_odd_lengths()
    {
        Assert.Equal([0x0a, 0xff, 0x1b], LsxCipher.ParseHex("0A-ff 1b"));
        Assert.Empty(LsxCipher.ParseHex("abc"));
    }

    [Fact]
    public void The_legacy_generator_matches_the_c_runtime()
    {
        var rand = new LegacyRand(7);
        Assert.Equal([61, 50190, 47983, 7040, 48289], Enumerable.Range(0, 5).Select(_ => rand.Next()));
    }

    [Fact]
    public void Challenge_keys_are_fresh_hex()
    {
        var first = LsxCipher.NewChallengeKey();
        var second = LsxCipher.NewChallengeKey();
        Assert.Matches("^[0-9a-f]{32}$", first);
        Assert.NotEqual(first, second);
    }
}
