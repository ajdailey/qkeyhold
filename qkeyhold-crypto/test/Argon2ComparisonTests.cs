using QKeyhold.Core.Cryptography;

namespace QKeyhold.Crypto.Tests;

/// <summary>Argon2 compared with BouncyCastle through the same interface.</summary>
public sealed class Argon2ComparisonTests
{
    private static readonly Argon2Variant[] _variants = Enum.GetValues<Argon2Variant>();

    private static readonly Argon2Version[] _versions = Enum.GetValues<Argon2Version>();

    private readonly SeededRandom _random = new(TestSettings.FuzzSeed);

    /// <summary>Every variant, version and number of lanes, with memory that is no multiple.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(13)]
    [InlineData(64)]
    public void Every_kind_gives_the_same_tag(int lanes)
    {
        foreach (var variant in _variants)
        {
            foreach (var version in _versions)
            {
                for (var passes = 1u; passes <= 3; passes++)
                {
                    var least = 8 * lanes;
                    foreach (var kibibytes in (int[])[least, least + 1, _random.Next(least, 900)])
                    {
                        Check(
                            new Argon2Cost(variant, passes, (uint)kibibytes, (uint)lanes)
                            {
                                Version = version,
                            },
                            _random.Next(100),
                            _random.Next(8, 64),
                            32
                        );
                    }
                }
            }
        }
    }

    /// <summary>Around the lengths at which the hash takes another block or another round.</summary>
    [Fact]
    public void Every_length_gives_the_same_tag()
    {
        var cost = new Argon2Cost(Argon2Variant.Id, 1, 8, 1);
        for (var tag = Argon2.LeastTag; tag <= 200; tag++)
        {
            Check(cost, 32, 16, tag);
        }
        foreach (var length in (int[])[0, 1, 7, 8, 84, 85, 100, 127, 128, 129, 1000, 1 << 20])
        {
            Check(cost, length, 16, 32);
            Check(cost, 32, length, 80);
        }
        Check(cost, (1 << 20) + 1, 16, Argon2.MostTag);
    }

    /// <summary>Slices long enough for the helpers, and for more than one block of addresses.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(8)]
    public void Long_slices_give_the_same_tag(int lanes)
    {
        foreach (var variant in _variants)
        {
            Check(new Argon2Cost(variant, 3, 16_001, (uint)lanes), 20, 16, 32);
        }
    }

    [Fact]
    public void Many_lanes_give_the_same_tag() =>
        CheckBest(new Argon2Cost(Argon2Variant.Id, 1, 256 << 10, 64), 80);

    /// <summary>More than one array of blocks.</summary>
    [Fact]
    public void Memory_in_several_arrays_gives_the_same_tag() =>
        CheckBest(new Argon2Cost(Argon2Variant.D, 1, (256 << 10) + 1000, 3), 32);

    private void Check(Argon2Cost cost, int password, int salt, int tag)
    {
        var input = _random.Bytes(password);
        var with = _random.Bytes(salt);
        using var expected = new BouncyArgon2().Derive(
            input,
            with,
            cost,
            tag,
            CancellationToken.None
        );
        foreach (var form in Forms.All)
        {
            using var actual = new Argon2(form).Derive(
                input,
                with,
                cost,
                tag,
                TestContext.Current.CancellationToken
            );
            Assert.True(
                expected.Span.SequenceEqual(actual.Span),
                $"{form} {cost} password {password} salt {salt} tag {tag}"
            );
        }
    }

    private void CheckBest(Argon2Cost cost, int tag)
    {
        var input = _random.Bytes(32);
        using var expected = new BouncyArgon2().Derive(
            input,
            input,
            cost,
            tag,
            CancellationToken.None
        );
        using var actual = new Argon2().Derive(
            input,
            input,
            cost,
            tag,
            TestContext.Current.CancellationToken
        );
        Assert.True(expected.Span.SequenceEqual(actual.Span));
    }
}
