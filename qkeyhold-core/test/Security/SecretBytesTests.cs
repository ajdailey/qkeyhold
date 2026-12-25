using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.Core.Tests.Security;

public sealed class SecretBytesTests
{
    [Fact]
    public void Dispose_clears_the_bytes()
    {
        using var secret = new SecretBytes([1, 2, 3]);
        var bytes = secret.Span;
        Assert.Equal<byte>([1, 2, 3], bytes.ToArray());
        Assert.Equal("(secret)", secret.ToString());

        secret.Dispose();

        Assert.Equal<byte>([0, 0, 0], bytes.ToArray());
        Assert.Throws<ObjectDisposedException>(() => secret.Span.Length);
    }

    [Fact]
    public void Credentials_dispose_their_parts()
    {
        using var password = new SecretText("mock");
        using var keyFile = new SecretBytes([1]);
        new DatabaseCredentials(password, keyFile).Dispose();

        Assert.Throws<ObjectDisposedException>(() => password.Span.Length);
        Assert.Throws<ObjectDisposedException>(() => keyFile.Span.Length);
    }

    /// <summary>Rounds, memory, work and lanes of 100, 1000, 5000 and 4.</summary>
    [Theory]
    [InlineData(KeyDerivationFunction.AesKdf, 100, 0, 1, true)]
    [InlineData(KeyDerivationFunction.AesKdf, 101, 0, 1, false)]
    [InlineData(KeyDerivationFunction.Argon2d, 5, 1000, 4, true)]
    [InlineData(KeyDerivationFunction.Argon2d, 6, 1000, 4, false)]
    [InlineData(KeyDerivationFunction.Argon2id, 1, 1001, 1, false)]
    [InlineData(KeyDerivationFunction.Argon2id, 1, 1000, 5, false)]
    [InlineData(KeyDerivationFunction.Argon2id, ulong.MaxValue, 1000, 1, false)]
    public void Limits_cover_each_value_and_their_product(
        KeyDerivationFunction function,
        ulong passes,
        ulong memory,
        uint lanes,
        bool expected
    ) =>
        Assert.Equal(
            expected,
            new KeyDerivationLimits(100, 1000, 5000, 4).Allow(
                new KeyDerivationCost(function, passes, memory, lanes)
            )
        );
}
