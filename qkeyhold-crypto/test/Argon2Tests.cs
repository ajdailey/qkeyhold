using System.Text;
using QKeyhold.Core.Cryptography;

namespace QKeyhold.Crypto.Tests;

/// <summary>Published results of Argon2, and what it refuses.</summary>
public sealed class Argon2Tests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static TheoryData<string, Argon2Variant, string> Rfc()
    {
        var data = new TheoryData<string, Argon2Variant, string>();
        foreach (var form in Forms.Names)
        {
            data.Add(
                form,
                Argon2Variant.D,
                "512b391b6f1162975371d30919734294f868e3be3984f3c1a13a4db9fabe4acb"
            );
            data.Add(
                form,
                Argon2Variant.I,
                "c814d9d1dc7f37aa13f0d77f2494bda1c8de6b016dd388d29952a4c4672b6ce8"
            );
            data.Add(
                form,
                Argon2Variant.Id,
                "0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659"
            );
        }
        return data;
    }

    /// <summary>RFC 9106, 5.1 to 5.3.</summary>
    [Theory]
    [MemberData(nameof(Rfc))]
    public void It_matches_the_RFC(string form, Argon2Variant variant, string expected)
    {
        using var tag = new Argon2(Forms.Of(form)).Derive(
            Repeat(1, 32),
            Repeat(2, 16),
            Repeat(3, 8),
            Repeat(4, 12),
            new Argon2Cost(variant, 3, 32, 4),
            32,
            Cancel
        );

        Assert.Equal(expected, Convert.ToHexStringLower(tag.Span));
    }

    /// <summary>
    /// The reference implementation, test.c: password <c>password</c>, salt <c>somesalt</c>.
    /// </summary>
    [Theory]
    [InlineData(65536, 1, "09316115d5cf24ed5a15a31a3ba326e5cf32edc24702987c02b6566f61913cf7")]
    [InlineData(256, 1, "9dfeb910e80bad0311fee20f9c0e2b12c17987b4cac90c2ef54d5b3021c68bfe")]
    [InlineData(256, 2, "6d093c501fd5999645e0ea3bf620d7b8be7fd2db59c20d9fff9539da2bf57037")]
    public void It_matches_the_reference_implementation(uint kibibytes, uint lanes, string expected)
    {
        using var tag = new Argon2().Derive(
            Encoding.ASCII.GetBytes("password"),
            Encoding.ASCII.GetBytes("somesalt"),
            new Argon2Cost(Argon2Variant.Id, 2, kibibytes, lanes),
            32,
            Cancel
        );

        Assert.Equal(expected, Convert.ToHexStringLower(tag.Span));
    }

    [Fact]
    public void It_supports_the_ranges_of_the_RFC_up_to_its_own_memory()
    {
        var argon2 = new Argon2();
        var most = new Argon2Cost(
            Argon2Variant.Id,
            uint.MaxValue,
            Argon2.MostKibibytes,
            Argon2.MostKibibytes / 8
        );
        var least = new Argon2Cost(Argon2Variant.D, 1, 8, 1);
        Assert.True(argon2.Supports(most));
        Assert.True(argon2.Supports(least));

        Argon2Cost[] refused =
        [
            most with
            {
                Kibibytes = Argon2.MostKibibytes + 1,
            },
            most with
            {
                Kibibytes = uint.MaxValue,
            },
            most with
            {
                Lanes = most.Lanes + 1,
            },
            most with
            {
                Lanes = Argon2.MostLanes + 1,
            },
            most with
            {
                Lanes = uint.MaxValue,
            },
            least with
            {
                Passes = 0,
            },
            least with
            {
                Lanes = 0,
            },
            least with
            {
                Kibibytes = 0,
            },
            least with
            {
                Kibibytes = 7,
            },
            least with
            {
                Kibibytes = 15,
                Lanes = 2,
            },
            least with
            {
                Variant = (Argon2Variant)3,
            },
            least with
            {
                Version = (Argon2Version)0x12,
            },
        ];
        Assert.All(refused, cost =>
        {
            Assert.False(argon2.Supports(cost));
            Assert.Throws<ArgumentException>(() => argon2.Derive([], [], cost, 32, Cancel));
        });
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(Argon2.LeastTag - 1)]
    [InlineData(Argon2.MostTag + 1)]
    [InlineData(int.MaxValue)]
    public void A_tag_length_out_of_range_is_refused(int length) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Argon2().Derive([], [], new Argon2Cost(Argon2Variant.Id, 1, 8, 1), length, Cancel)
        );

    private static byte[] Repeat(byte value, int count) => [.. Enumerable.Repeat(value, count)];
}
