using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The credentials a key is derived from.</summary>
public sealed class KeyTests
{
    /// <summary>
    /// A lock during the derivation: the key is that of the credentials, not of zeros, which everybody
    /// could compute.
    /// </summary>
    [Fact]
    public void Credentials_disposed_during_the_derivation_give_their_key()
    {
        var cost = new KeyDerivationCost(KeyDerivationFunction.Argon2id, 1, 8192, 1);
        using var credentials = Fixture.Credentials(Fixture.Password, Fixture.KeyFile);
        var argon2 = new MeanwhileArgon2(credentials.Dispose);
        using var key = Assert
            .IsType<DeriveResult.Derived>(
                new KdbxWriter(argon2, Engine.Ciphers).DeriveKey(
                    credentials,
                    cost,
                    TestContext.Current.CancellationToken
                )
            )
            .Key;

        Assert.Throws<ObjectDisposedException>(() => credentials.KeyFile!.Span.Length);
        using var again = Fixture.Credentials(Fixture.Password, Fixture.KeyFile);
        Assert.Null(Engine.Reader().Check(again, key, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Credentials_need_a_part()
    {
        using var none = Fixture.Credentials(null);
        foreach (var file in (MockFile[])[MockFile.Version3(), MockFile.Version4()])
        {
            Assert.Equal(
                new OpenResult.Refused(DatabaseError.NoCredentials),
                Fixture.Open(file.Build(), none)
            );
        }
    }

    /// <summary>
    /// As U+FFFD, the first two would give the same key. No data of a theory: the test runner would
    /// replace the halves itself.
    /// </summary>
    [Fact]
    public void Half_a_character_in_a_password_is_refused() =>
        Assert.All(
            (string[])["mock\ud83d", "mock\ud83e", "\ude00mock", "a\ude00\ud83db"],
            password =>
                Assert.Equal(
                    DatabaseError.UnpairedSurrogate,
                    Fixture.Refusal(MockFile.Version4().Build(), password)
                )
        );

    /// <summary>Runs something of the test when it has its input, then derives the key.</summary>
    private sealed class MeanwhileArgon2(Action meanwhile) : IArgon2
    {
        public bool Supports(Argon2Cost cost) => Engine.Argon2.Supports(cost);

        public SecretBytes Derive(
            ReadOnlySpan<byte> password,
            ReadOnlySpan<byte> salt,
            Argon2Cost cost,
            int tagLength,
            CancellationToken cancel
        )
        {
            meanwhile();
            return Engine.Argon2.Derive(password, salt, cost, tagLength, cancel);
        }
    }
}
