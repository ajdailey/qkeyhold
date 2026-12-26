using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests.Crypto;

/// <summary>
/// Published vectors, and equations that define an algorithm where none is published. The other
/// vectors of Argon2 and those of the stream ciphers are tests of <c>qkeyhold-crypto</c>.
/// </summary>
public sealed class KnownAnswerTests
{
    /// <summary>
    /// The reference implementation of Argon2, test.c: password <c>password</c>, salt
    /// <c>somesalt</c>. They show that a cost reaches the algorithm unchanged. Fixtures of KeePass cover
    /// version 0x10.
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
        using var derived = new KeyDerivationRunner(Engine.Argon2).Run(
            key,
            new KeyDerivationCost(function, passes, memory * 1024, lanes)
            {
                Argon2Version = version,
            },
            "somesalt"u8.ToArray(),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(expected, Convert.ToHexStringLower(derived.Key.Span));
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
