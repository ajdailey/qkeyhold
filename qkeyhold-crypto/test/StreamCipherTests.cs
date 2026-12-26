using System.Text;
using QKeyhold.Core.Cryptography;

namespace QKeyhold.Crypto.Tests;

/// <summary>ChaCha20 and Salsa20.</summary>
public sealed class StreamCipherTests
{
    private static readonly byte[] _key = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];

    private readonly SeededRandom _random = new(TestSettings.FuzzSeed);

    public static TheoryData<string> AllForms => [.. Forms.Names];

    /// <summary>RFC 8439, 2.3.2 and Appendix A.1, vector 1.</summary>
    [Theory]
    [MemberData(nameof(AllForms))]
    public void ChaCha20_matches_the_blocks_of_the_RFC(string form)
    {
        Assert.Equal(
            "10f1e7e4d13b5915500fdd1fa32071c4c7d1f4c733c068030422aa9ac3d46c4e"
                + "d2826446079faa0914c2d705d98b02a2b5129cd1de164eb9cbd083e8a2503c4e",
            Stream(
                new ChaCha20(
                    _key,
                    Convert.FromHexString("000000090000004a00000000"),
                    Forms.Of(form),
                    next: 1
                )
            )
        );
        Assert.Equal(
            "76b8e0ada0f13d90405d6ae55386bd28bdd219b8a08ded1aa836efcc8b770dc7"
                + "da41597c5157488d7724e03fb8d84a376a43b8f41518a11cc387b669b2ee6586",
            Stream(new ChaCha20(new byte[32], new byte[12], Forms.Of(form)))
        );
    }

    /// <summary>RFC 8439, 2.4.2: the text starts at block 1.</summary>
    [Theory]
    [MemberData(nameof(AllForms))]
    public void ChaCha20_matches_the_text_of_the_RFC(string form)
    {
        var text = Encoding.ASCII.GetBytes(
            "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it."
        );
        using var cipher = new ChaCha20(
            _key,
            Convert.FromHexString("000000000000004a00000000"),
            Forms.Of(form)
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

    /// <summary>
    /// The specification of Salsa20, section 9: the key bytes 1 to 16 and 201 to 216, and the nonce
    /// with the block number 101 to 116.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllForms))]
    public void Salsa20_matches_its_specification(string form)
    {
        byte[] key =
        [
            .. Enumerable.Range(1, 16).Select(i => (byte)i),
            .. Enumerable.Range(201, 16).Select(i => (byte)i),
        ];
        byte[] nonce = [.. Enumerable.Range(101, 16).Select(i => (byte)i)];
        // csharpier-ignore
        byte[] expected =
        [
            69, 37, 68, 39, 41, 15, 107, 193, 255, 139, 122, 6, 170, 233, 217, 98,
            89, 144, 182, 106, 21, 51, 200, 65, 239, 49, 222, 34, 215, 114, 40, 126,
            104, 197, 7, 225, 197, 153, 31, 2, 102, 78, 76, 176, 84, 245, 246, 184,
            177, 160, 133, 130, 6, 72, 149, 119, 192, 195, 132, 236, 234, 103, 246, 74,
        ];

        Assert.Equal(
            Convert.ToHexStringLower(expected),
            Stream(
                new Salsa20(
                    key,
                    nonce.AsSpan(0, 8),
                    Forms.Of(form),
                    BitConverter.ToUInt64(nonce, 8)
                )
            )
        );
    }

    /// <summary>eSTREAM, Salsa20/20 with 256 bits, set 1, vector 0.</summary>
    [Theory]
    [MemberData(nameof(AllForms))]
    public void Salsa20_matches_the_eSTREAM_vector(string form)
    {
        var key = new byte[32];
        key[0] = 0x80;

        Assert.Equal(
            "e3be8fdd8beca2e3ea8ef9475b29a6e7003951e1097a5c38d23b7a5fad9f6844"
                + "b22c97559e2723c7cbbd3fe4fc8d9a0744652a83e72a9c461876af4d7ef1a117",
            Stream(new Salsa20(key, new byte[8], Forms.Of(form)))
        );
    }

    /// <summary>Two parts whose lengths take every value around the blocks, then the rest.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_cut_gives_the_stream_of_BouncyCastle(bool isSalsa)
    {
        var key = _random.Bytes(32);
        var nonce = _random.Bytes(isSalsa ? 8 : 12);
        var expected = _random.Bytes(1200);
        var plain = expected.ToArray();
        using (var cipher = Start(new BouncyStreamCiphers(), isSalsa, key, nonce))
        {
            cipher.Process(expected);
        }
        foreach (var form in Forms.All)
        {
            for (var first = 0; first <= 130; first++)
            {
                foreach (var second in (int[])[0, 1, 63, 64, 65, 127, 128, 129, 255, 256, 257, 700])
                {
                    var actual = plain.ToArray();
                    using var cipher = Start(form, isSalsa, key, nonce);
                    cipher.Process(actual.AsSpan(0, first));
                    cipher.Process(actual.AsSpan(first, second));
                    cipher.Process(actual.AsSpan(first + second));
                    Assert.True(
                        expected.AsSpan().SequenceEqual(actual),
                        $"{form} {first} {second}"
                    );
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_long_stream_in_random_parts_equals_BouncyCastle(bool isSalsa)
    {
        var key = _random.Bytes(32);
        var nonce = _random.Bytes(isSalsa ? 8 : 12);
        var expected = new byte[TestSettings.FuzzBytes];
        using (var cipher = Start(new BouncyStreamCiphers(), isSalsa, key, nonce))
        {
            cipher.Process(expected);
        }
        using var ours = Start(new StreamCiphers(), isSalsa, key, nonce);
        var actual = new byte[expected.Length];
        for (int at = 0, size; at < actual.Length; at += size)
        {
            size = Math.Min(_random.Next(5000), actual.Length - at);
            ours.Process(actual.AsSpan(at, size));
        }

        Assert.True(expected.AsSpan().SequenceEqual(actual));
    }

    /// <summary>The last blocks of the 32-bit block number, then the refusal.</summary>
    [Theory]
    [MemberData(nameof(AllForms))]
    public void ChaCha20_refuses_to_repeat_its_stream(string form)
    {
        var plain = new byte[8 * 64];
        using (var check = new ChaCha20(_key, new byte[12], VectorForm.Plain, uint.MaxValue - 7))
        {
            check.Process(plain);
        }
        using var cipher = new ChaCha20(_key, new byte[12], Forms.Of(form), uint.MaxValue - 7);
        var tooLong = new byte[plain.Length + 1];
        Assert.Throws<InvalidOperationException>(() => cipher.Process(tooLong));
        Assert.All(tooLong, each => Assert.Equal(0, each));

        var last = new byte[plain.Length];
        cipher.Process(last.AsSpan(0, last.Length - 1));
        cipher.Process(last.AsSpan(last.Length - 1));
        Assert.Equal(plain, last);
        cipher.Process([]);
        Assert.Throws<InvalidOperationException>(() => cipher.Process(new byte[1]));
    }

    /// <summary>The block number goes on into its upper half.</summary>
    [Theory]
    [MemberData(nameof(AllForms))]
    public void Salsa20_counts_beyond_32_bits(string form)
    {
        using var next = new Salsa20(_key, new byte[8], VectorForm.Plain, 1UL << 32);
        using var cipher = new Salsa20(_key, new byte[8], Forms.Of(form), uint.MaxValue);
        var both = new byte[128];
        cipher.Process(both);

        Assert.Equal(Stream(next), Convert.ToHexStringLower(both.AsSpan(64)));
    }

    [Fact]
    public void Its_memory_is_cleared_and_a_disposed_stream_refuses()
    {
        foreach (var form in Forms.All)
        {
            foreach (var isSalsa in (bool[])[false, true])
            {
                using var watched = new WatchedMemory();
                var cipher = Start(form, isSalsa, _key, new byte[isSalsa ? 8 : 12]);
                cipher.Process(new byte[300]);
                Assert.True(watched.HoldsData);
                cipher.Dispose();

                watched.AssertCleared(1);
                Assert.Throws<ObjectDisposedException>(() => cipher.Process(new byte[1]));
            }
        }
    }

    /// <summary>
    /// The dispose begins between two parts of a call. Without a key the rest would be a stream that
    /// everybody can compute.
    /// </summary>
    [Theory]
    [InlineData(false, 3 * BlockCipherStream.PartBytes)]
    [InlineData(true, 3 * BlockCipherStream.PartBytes)]
    [InlineData(false, 10)]
    [InlineData(true, 10)]
    public async Task A_dispose_during_a_call_gives_out_nothing(bool isSalsa, int length)
    {
        using var watched = new WatchedMemory();
        using var cipher = Start(VectorForms.Best, isSalsa, _key, new byte[isSalsa ? 8 : 12]);
        var parts = 0;
        var disposing = Task.CompletedTask;
        cipher.PartEnds = () =>
        {
            parts++;
            disposing = Task.Run(cipher.Dispose, CancellationToken.None);
            Assert.True(SpinWait.SpinUntil(() => cipher.IsDisposed, TestSettings.Bound));
        };
        var bytes = _random.Bytes(length);

        Assert.Throws<ObjectDisposedException>(() => cipher.Process(bytes));

        await disposing.Bounded();
        Assert.Equal(1, parts);
        Assert.False(bytes.AsSpan().ContainsAnyExcept((byte)0));
        watched.AssertCleared(1);
    }

    /// <summary>The dispose comes at any moment: the call gives the right bytes or none.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_dispose_at_any_moment_gives_out_no_wrong_byte(bool isSalsa)
    {
        var nonce = new byte[isSalsa ? 8 : 12];
        var expected = new byte[4 << 20];
        using (var whole = Start(VectorForms.Best, isSalsa, _key, nonce))
        {
            whole.Process(expected);
        }
        var none = new byte[expected.Length];
        for (var i = 0; i < 40; i++)
        {
            using var cipher = Start(VectorForms.Best, isSalsa, _key, nonce);
            using var started = new ManualResetEventSlim();
            var spins = _random.Next(200_000);
            var disposing = Task.Run(
                () =>
                {
                    started.Set();
                    Thread.SpinWait(spins);
                    cipher.Dispose();
                },
                CancellationToken.None
            );
            var bytes = new byte[expected.Length];
            Assert.True(started.Wait(TestSettings.Bound, TestContext.Current.CancellationToken));
            var isWhole = true;
            try
            {
                cipher.Process(bytes);
            }
            catch (ObjectDisposedException)
            {
                isWhole = false;
            }
            await disposing.Bounded();

            Assert.True(bytes.AsSpan().SequenceEqual(isWhole ? expected : none));
        }
    }

    [Fact]
    public void Wrong_lengths_are_refused()
    {
        var ciphers = new StreamCiphers();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ciphers.ChaCha20(new byte[16], new byte[12])
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ciphers.ChaCha20(new byte[32], new byte[8])
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ciphers.Salsa20(new byte[16], new byte[8])
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ciphers.Salsa20(new byte[32], new byte[12])
        );
    }

    private static IStreamCipher Start(
        IStreamCiphers ciphers,
        bool isSalsa,
        byte[] key,
        byte[] nonce
    ) => isSalsa ? ciphers.Salsa20(key, nonce) : ciphers.ChaCha20(key, nonce);

    private static BlockCipherStream Start(
        VectorForm form,
        bool isSalsa,
        byte[] key,
        byte[] nonce
    ) => isSalsa ? new Salsa20(key, nonce, form) : new ChaCha20(key, nonce, form);

    private static string Stream(BlockCipherStream cipher)
    {
        using (cipher)
        {
            var stream = new byte[64];
            cipher.Process(stream);
            return Convert.ToHexStringLower(stream);
        }
    }
}
