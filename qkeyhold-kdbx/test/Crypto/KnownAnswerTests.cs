using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Crypto;

/// <summary>Published vectors, and equations that define an algorithm where none is published.</summary>
public sealed class KnownAnswerTests
{
    /// <summary>
    /// RFC 9106, 5.1 and 5.3. The vectors use a secret and associated data, which KDBX does not
    /// have, so the library is called directly. Type 0 is Argon2d, 2 is Argon2id.
    /// </summary>
    [Theory]
    [InlineData(0, "512b391b6f1162975371d30919734294f868e3be3984f3c1a13a4db9fabe4acb")]
    [InlineData(2, "0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659")]
    public void Argon2_matches_the_RFC(int type, string expected)
    {
        var generator = new Argon2BytesGenerator();
        generator.Init(
            new Argon2Parameters.Builder(type)
                .WithVersion(0x13)
                .WithSalt(Repeat(2, 16))
                .WithSecret(Repeat(3, 8))
                .WithAdditional(Repeat(4, 12))
                .WithIterations(3)
                .WithMemoryAsKB(32)
                .WithParallelism(4)
                .Build()
        );
        var derived = new byte[32];
        generator.GenerateBytes(Repeat(1, 32), derived);

        Assert.Equal(expected, Convert.ToHexStringLower(derived));
    }

    private static byte[] Repeat(byte value, int count) => [.. Enumerable.Repeat(value, count)];

    /// <summary>
    /// The reference implementation of Argon2, test.c: password <c>password</c>, salt
    /// <c>somesalt</c>. Fixtures of KeePass cover version 0x10.
    /// </summary>
    [Theory]
    [InlineData(
        KeyDerivationFunction.Argon2id,
        0x13,
        2,
        65536,
        1,
        "09316115d5cf24ed5a15a31a3ba326e5cf32edc24702987c02b6566f61913cf7"
    )]
    [InlineData(
        KeyDerivationFunction.Argon2id,
        0x13,
        2,
        256,
        1,
        "9dfeb910e80bad0311fee20f9c0e2b12c17987b4cac90c2ef54d5b3021c68bfe"
    )]
    [InlineData(
        KeyDerivationFunction.Argon2id,
        0x13,
        2,
        256,
        2,
        "6d093c501fd5999645e0ea3bf620d7b8be7fd2db59c20d9fff9539da2bf57037"
    )]
    public void Argon2_matches_the_reference_implementation(
        KeyDerivationFunction function,
        uint version,
        ulong passes,
        ulong memory,
        uint lanes,
        string expected
    )
    {
        using var key = new SecretBytes("password"u8);
        using var derived = Argon2.Derive(
            key,
            new KeyDerivationSettings(
                new KeyDerivationCost(function, passes, memory * 1024, lanes),
                "somesalt"u8.ToArray(),
                version
            ),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(expected, Convert.ToHexStringLower(derived.Span));
    }

    /// <summary>RFC 8439, 2.4.2: the text starts at block 1.</summary>
    [Fact]
    public void ChaCha20_matches_the_RFC()
    {
        var text = Encoding.ASCII.GetBytes(
            "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it."
        );
        using var cipher = StreamCipher.ChaCha20(
            [.. Enumerable.Range(0, 32).Select(i => (byte)i)],
            Convert.FromHexString("000000000000004a00000000")
        );
        cipher.Process(new byte[64]);
        cipher.Process(text);

        Assert.Equal(
            "6e2e359a2568f98041ba0728dd0d6981e97e7aec1d4360c20a27afccfd9fae0bf91b65c5524733ab8f593dabcd62b357"
                + "1639d624e65152ab8f530c359f0861d807ca0dbf500d6a6156a38e088a22b65e52bc514d16ccf806818ce91ab7793736"
                + "5af90bbf74a35be6b40b8eedf2785e42874d",
            Convert.ToHexStringLower(text)
        );
    }

    /// <summary>eSTREAM, Salsa20/20 with 256 bits, set 1, vector 0.</summary>
    [Fact]
    public void Salsa20_matches_the_eSTREAM_vector()
    {
        var key = new byte[32];
        key[0] = 0x80;
        var stream = new byte[64];
        using var cipher = StreamCipher.Salsa20(key, new byte[8]);
        cipher.Process(stream);

        Assert.Equal(
            "E3BE8FDD8BECA2E3EA8EF9475B29A6E7003951E1097A5C38D23B7A5FAD9F6844"
                + "B22C97559E2723C7CBBD3FE4FC8D9A0744652A83E72A9C461876AF4D7EF1A117",
            Convert.ToHexString(stream)
        );
    }

    /// <summary>A value split over calls uses the same stream as one in a single call.</summary>
    [Fact]
    public void A_key_stream_does_not_depend_on_the_parts()
    {
        var whole = new byte[1000];
        var parts = new byte[1000];
        using (var cipher = StreamCipher.ChaCha20(new byte[32], new byte[12]))
        {
            cipher.Process(whole);
        }
        using (var cipher = StreamCipher.ChaCha20(new byte[32], new byte[12]))
        {
            for (int at = 0, size = 0; at < parts.Length; at += size)
            {
                size = Math.Min(size + 1, parts.Length - at);
                cipher.Process(parts.AsSpan(at, size));
            }
        }

        Assert.Equal(whole, parts);
    }

    /// <summary>
    /// FIPS 197 defines one encryption; AES-KDF is that, again and again. The rounds cover one call
    /// of CBC, its end and the start of the next.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(65537)]
    [InlineData(131073)]
    public void Aes_kdf_equals_repeated_encryption(int rounds)
    {
        var seed = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var expected = Enumerable.Range(100, 32).Select(i => (byte)i).ToArray();
        using var key = new SecretBytes(expected);
        using var derived = AesKdf.Derive(
            key,
            seed,
            (ulong)rounds,
            TestContext.Current.CancellationToken
        );

        using var aes = Aes.Create();
        aes.Key = seed;
        for (var i = 0; i < rounds; i++)
        {
#pragma warning disable CA5358 // The definition of AES-KDF is AES in ECB mode.
            aes.EncryptEcb(expected, expected, PaddingMode.None);
#pragma warning restore CA5358
        }
        Assert.Equal(SHA256.HashData(expected), derived.Span);
    }
}
