using Org.BouncyCastle.Crypto.Digests;

namespace QKeyhold.Crypto.Tests;

/// <summary>BLAKE2b.</summary>
public sealed class Blake2bTests
{
    /// <summary>RFC 7693, Appendix A.</summary>
    [Fact]
    public void It_matches_the_RFC()
    {
        using var hash = new Blake2b();
        var result = new byte[64];
        hash.Hash("abc"u8, result);

        Assert.Equal(
            "ba80a53f981c4d0d6a2797b69f12f6e94c212f14685ac4b74b12bb6fdbffa2d1"
                + "7d87c5392aab792dc252d5de4533cc9518d38aa8dbf1925ab92386edd4009923",
            Convert.ToHexStringLower(result)
        );
    }

    /// <summary>One object for all, so that nothing of one hash gets into the next.</summary>
    [Fact]
    public void It_equals_BouncyCastle_for_every_length()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        using var hash = new Blake2b();
        for (var length = 0; length <= 400; length++)
        {
            var input = random.Bytes(length);
            var size = 1 + (length % 64);
            var expected = new byte[size];
            var digest = new Blake2bDigest(size * 8);
            digest.BlockUpdate(input);
            digest.DoFinal(expected, 0);

            var actual = new byte[size];
            hash.Hash(input, actual);
            Assert.Equal(expected, actual);

            hash.Begin(size);
            var cut = random.Next(length + 1);
            hash.Add(input.AsSpan(0, cut));
            hash.Add(input.AsSpan(cut));
            hash.End(actual);
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void Its_memory_is_cleared()
    {
        using var watched = new WatchedMemory();
        using (var hash = new Blake2b())
        {
            hash.Hash("mock"u8, new byte[64]);
            Assert.True(watched.HoldsData);
        }
        watched.AssertCleared(1);
    }
}
