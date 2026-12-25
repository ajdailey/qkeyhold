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

    /// <summary>The hook with which other tests see that a buffer was cleared.</summary>
    [Fact]
    public void A_test_sees_each_array_and_that_it_was_cleared()
    {
        var made = new List<byte[]>();
        SecretBytes.Made.Value = made.Add;

        using var secret = new SecretBytes([1, 2]);
        secret.Memory.Span[0] = 3;
        using (var copy = secret.Copy())
        {
            Assert.Equal(
                [
                    [3, 2],
                    [3, 2],
                ],
                made
            );
        }

        Assert.Equal(
            [
                [3, 2],
                [0, 0],
            ],
            made
        );
        secret.Dispose();
        Assert.Throws<ObjectDisposedException>(() => secret.Memory.Length);
    }

    [Fact]
    public void Characters_are_cleared_and_the_buffer_can_be_used_again()
    {
        char[]? made = null;
        SecretCharacters.Made.Value = array => made = array;
        using var characters = new SecretCharacters(2);
        "ab".CopyTo(characters.Span);
        Assert.Equal("ab", made!);

        characters.Clear();
        Assert.Equal("\0\0", made!);

        "cd".CopyTo(characters.Array);
        characters.Dispose();
        Assert.Equal("\0\0", made!);
    }

    /// <summary>
    /// A copy is whole or there is none, on a processor that reorders memory accesses too.
    /// </summary>
    [Fact]
    public async Task A_copy_during_a_dispose_is_whole_or_refused()
    {
        var expected = Enumerable.Repeat((byte)1, 4096).ToArray();
        for (var i = 0; i < 2000; i++)
        {
            var secret = new SecretBytes(expected);
            using var start = new Barrier(2);
            var copy = Task.Run(
                () =>
                {
                    start.SignalAndWait(TestSettings.Bound);
                    try
                    {
                        using var taken = secret.Copy();
                        return taken.Span.ToArray();
                    }
                    catch (ObjectDisposedException)
                    {
                        return expected;
                    }
                },
                TestContext.Current.CancellationToken
            );
            start.SignalAndWait(TestSettings.Bound, TestContext.Current.CancellationToken);
            secret.Dispose();
            Assert.Equal(
                expected,
                await copy.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken)
            );
        }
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
