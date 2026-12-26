using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Key files, limits, a cancel, and what is cleared.</summary>
public sealed class KeyTests
{
    private const string Digits =
        "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";

    private static readonly byte[] _key = Convert.FromHexString(Digits);

    /// <summary>The start of the SHA-256 of the key.</summary>
    private static readonly string _check = Convert.ToHexString(SHA256.HashData(_key))[..8];

    /// <summary>Each form was tried with KeePass 2.62; <c>docs/format.md</c> has the results.</summary>
    [Fact]
    public void A_key_file_gives_its_key()
    {
        var base64 = Convert.ToBase64String(_key);
        Assert.All(
            (string[])
                [
                    Digits,
                    Digits.ToUpperInvariant(),
                    Xml("1.00", $"<Data>{base64}</Data>"),
                    Xml("1.0", $"<Data>\n {base64[..9]} {base64[9..]}\t</Data>"),
                    Xml("2.0", $"<Data Hash=\"{_check}\">\n{Digits[..32]}\n {Digits[32..]}</Data>"),
                    Xml("2.1", $"<Data Hash=\"{_check.ToLowerInvariant()}\">{Digits}</Data>"),
                    Xml("2.0", $"<Data>{Digits}</Data>"),
                    "\ufeff" + Xml("2.0", $"<Data Hash=\"{_check}\">{Digits}</Data>"),
                    "\n" + Xml("1.00", $"<Data>{base64}</Data>")[22..],
                ],
            file => Assert.Equal(_key, Key(Encoding.UTF8.GetBytes(file)))
        );
        Assert.Equal(_key, Key(_key));
        Assert.Equal([1, 2], Key(Encoding.UTF8.GetBytes(Xml("1.00", "<Data>AQI=</Data>"))));
    }

    /// <summary>
    /// The text of a key goes through a buffer for characters. The parser stops in the middle of it when
    /// the file is not well-formed or the user cancels.
    /// </summary>
    [Theory]
    [InlineData("</Data>", false)]
    [InlineData("<Inner/></Data>", false)]
    [InlineData("&mock;</Data>", false)]
    [InlineData("</Data>", true)]
    public void The_characters_of_a_key_are_cleared(string end, bool cancels)
    {
        // The parser asks for more than one part of the file.
        var data = $"<Data>{new string('A', cancels ? 20_000 : 64)}{end}";
        using var file = new SecretBytes(Encoding.UTF8.GetBytes(Xml("1.00", data)));
        using var cancel = new CancellationTokenSource();
        var made = new List<char[]>();
        SecretCharacters.Made.Value = array =>
        {
            made.Add(array);
            if (cancels)
            {
                cancel.Cancel();
            }
        };

        var failure = Record.Exception(() => KeyFile.ReadKey(file, cancel.Token).Dispose());

        Assert.Equal(cancels, failure is OperationCanceledException);
        // A broken file is read twice.
        Assert.NotEmpty(made);
        Assert.All(made, each => Assert.False(each.AsSpan().ContainsAnyExcept('\0')));
    }

    [Fact]
    public void Any_other_file_gives_its_hash() =>
        Assert.All(
            (string[])
                [
                    "",
                    "x",
                    Digits + "\n",
                    Digits[1..],
                    "\ufeff" + Digits,
                    "x" + Digits[1..],
                    "<Other/>",
                    "<KeyFile>",
                    Xml("2.0", $"<Data>{Digits}</Data>") + "<",
                    "<!DOCTYPE KeyFile>" + Xml("2.0", $"<Data>{Digits}</Data>")[22..],
                ],
            file =>
            {
                var bytes = Encoding.UTF8.GetBytes(file);
                Assert.Equal(SHA256.HashData(bytes), Key(bytes));
            }
        );

    /// <summary>The parser reads them itself.</summary>
    [Fact]
    public void A_key_file_in_another_encoding_has_the_same_key()
    {
        var text = Xml("2.0", $"<Data>{Digits}</Data>");
        var key = Key(Encoding.UTF8.GetBytes(text));
        Assert.All(
            (Encoding[])
                [
                    new UTF8Encoding(true),
                    Encoding.Latin1,
                    new UnicodeEncoding(false, true),
                    new UnicodeEncoding(true, true),
                ],
            encoding =>
            {
                var name = encoding is UnicodeEncoding ? "utf-16" : encoding.WebName;
                var file =
                    $"<?xml version=\"1.0\" encoding=\"{name}\"?><!-- \u00e9 -->"
                    + text[text.IndexOf("<KeyFile", StringComparison.Ordinal)..];
                Assert.Equal(key, Key([.. encoding.GetPreamble(), .. encoding.GetBytes(file)]));
            }
        );
        byte[] broken = [.. "<?xml version=\"1.0\" encoding=\"utf-16\"?>"u8, 0xFF];
        Assert.Equal(SHA256.HashData(broken), Key(broken));
    }

    [Fact]
    public void A_key_file_without_a_usable_key_is_refused() =>
        Assert.All(
            (string[])
                [
                    "<KeyFile/>",
                    Xml("1.00", ""),
                    Xml("1.00", "<Data/>"),
                    Xml("1.00", "<Data>***</Data>"),
                    Xml("1.00", "<Data><b/></Data>"),
                    Xml("2.0", $"<Data Hash=\"00000000\">{Digits}</Data>"),
                    Xml("2.0", $"<Data Hash=\"\">{Digits}</Data>"),
                    Xml("2.0", $"<Data Hash=\"{_check}\">{Digits[1..]}</Data>"),
                    Xml("2.0", "<Data>xx</Data>"),
                    Xml("3.0", $"<Data>{Digits}</Data>"),
                    Xml("", $"<Data>{Digits}</Data>"),
                ],
            file =>
            {
                using var credentials = new DatabaseCredentials(
                    null,
                    new SecretBytes(Encoding.UTF8.GetBytes(file))
                );
                Assert.Equal(
                    new OpenResult.Refused(DatabaseError.DamagedKeyFile),
                    Fixture.Open(MockFile.Version4().Build(), credentials)
                );
            }
        );

    /// <summary>
    /// The result names what the file asks for. No memory is taken: the largest value here is one
    /// a computer does not have.
    /// </summary>
    [Fact]
    public void A_cost_over_the_limit_is_returned_and_not_paid()
    {
        (byte[] Parameters, KeyDerivationCost Cost)[] cases =
        [
            (
                MockFile.AesKdf(ulong.MaxValue),
                new KeyDerivationCost(KeyDerivationFunction.AesKdf, ulong.MaxValue, 0, 1)
            ),
            (
                MockFile.Argon2(1, int.MaxValue, 1),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, 1, int.MaxValue, 1)
            ),
            (
                MockFile.Argon2(1, 1UL << 31, 1),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, 1, 1UL << 31, 1)
            ),
            (
                MockFile.Argon2(1, 1UL << 34, 1),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, 1, 1UL << 34, 1)
            ),
            (
                MockFile.Argon2(int.MaxValue, 1 << 20, 1),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, int.MaxValue, 1 << 20, 1)
            ),
            (
                MockFile.Argon2(1, 1 << 20, 65),
                new KeyDerivationCost(KeyDerivationFunction.Argon2d, 1, 1 << 20, 65)
            ),
        ];
        Assert.All(cases, each =>
        {
            using var credentials = Fixture.Credentials(Fixture.Password);
            var before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(
                new OpenResult.OverLimit(each.Cost, KeyDerivationLimits.Default),
                Fixture.Open(MockFile.Version4().With(11, each.Parameters).Build(), credentials)
            );
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
        });
        using var password = Fixture.Credentials(Fixture.Password);
        Assert.IsType<OpenResult.OverLimit>(
            Fixture.Open(
                MockFile.Version3().With(6, BitConverter.GetBytes(ulong.MaxValue)).Build(),
                password
            )
        );
    }

    [Fact]
    public void The_caller_can_raise_the_limit()
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        var file = Fixture.Read("keepass-40-aes-aeskdf-password.kdbx");
        var low = KeyDerivationLimits.Default with { Rounds = 5002 };

        Assert.IsType<OpenResult.OverLimit>(Open(file, credentials, low));
        var opened = Assert.IsType<OpenResult.Opened>(
            Open(file, credentials, low with { Rounds = 5003 })
        );
        opened.Database.Dispose();
    }

    /// <summary>Values the format or RFC 9106 does not allow, whatever the limit is.</summary>
    [Theory]
    [InlineData(0, 1 << 20, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 0, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 8191, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 1 << 20, 0, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 1 << 20, 129, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, 1 << 20, 1, 0x13, 7, DatabaseError.InvalidContent)]
    [InlineData(1, 1 << 20, 1, 0x12, 32, DatabaseError.UnsupportedKeyDerivation)]
    [InlineData(1, 1L << 42, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(1, -1, 1, 0x13, 32, DatabaseError.InvalidContent)]
    [InlineData(-1, 1 << 20, 1, 0x13, 32, DatabaseError.InvalidContent)]
    public void Values_outside_the_format_are_refused(
        long passes,
        long memory,
        uint lanes,
        uint version,
        int saltLength,
        DatabaseError error
    ) =>
        Assert.Equal(
            error,
            Fixture.Refusal(
                MockFile
                    .Version4()
                    .With(
                        11,
                        MockFile.Argon2((ulong)passes, (ulong)memory, lanes, version, saltLength)
                    )
                    .Build()
            )
        );

    /// <summary>
    /// The work asked for takes hours, so the test ends in time only if the cancel takes effect. The
    /// cancel comes from another thread while the derivation runs.
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task A_cancel_ends_the_derivation(bool isArgon2, uint lanes)
    {
        var file = MockFile
            .Version4()
            .With(
                11,
                isArgon2 ? MockFile.Argon2(1_000_000, 16 << 20, lanes) : MockFile.AesKdf(1UL << 50)
            )
            .Build();
        using var credentials = Fixture.Credentials(Fixture.Password);
        using var cancel = new CancellationTokenSource();
        using var stream = new SignalStream(file);
        var limits = new KeyDerivationLimits(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, 64);
        var open = Task.Run(
            () => Engine.Reader().Open(stream, credentials, limits, cancel.Token),
            TestContext.Current.CancellationToken
        );
        await stream.HeaderRead.Bounded();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.Bounded());
    }

    [Fact]
    public void A_cancel_before_the_start_ends_the_opening()
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        foreach (var file in (MockFile[])[MockFile.Version3(), MockFile.Version4()])
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Engine
                    .Reader()
                    .Open(
                        new MemoryStream(file.Build()),
                        credentials,
                        KeyDerivationLimits.Default,
                        new CancellationToken(true)
                    )
            );
        }
    }

    /// <summary>
    /// One step above what Argon2 takes here, with every limit lifted and with the default ones: nobody
    /// is asked to accept a cost that cannot be paid.
    /// </summary>
    [Theory]
    [InlineData(1, (1L << 34) + 1024, 1)]
    [InlineData(1, (1L << 42) - 1024, 1)]
    [InlineData(1, 1L << 37, 0x00FFFFFF)]
    public void A_cost_nothing_here_can_pay_is_refused(long passes, long memory, int lanes)
    {
        var file = MockFile
            .Version4()
            .With(11, MockFile.Argon2((ulong)passes, (ulong)memory, (uint)lanes))
            .Build();
        using var credentials = Fixture.Credentials(Fixture.Password);
        foreach (
            var limits in (KeyDerivationLimits[])
                [
                    KeyDerivationLimits.Default,
                    new(ulong.MaxValue, ulong.MaxValue, ulong.MaxValue, uint.MaxValue),
                ]
        )
        {
            Assert.Equal(
                new OpenResult.Refused(DatabaseError.UnsupportedKeyDerivation),
                Open(file, credentials, limits)
            );
        }
    }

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

    /// <summary>
    /// The hash of the file in place of an error would be another key. The parser took 350 MiB for
    /// 3 MB of attributes.
    /// </summary>
    [Fact]
    public void An_xml_key_file_beyond_the_limit_is_refused()
    {
        var attributes = string.Concat(Enumerable.Range(0, 20_000).Select(i => $" a{i}=\"\""));
        var blanks = new string(' ', KeyFile.MostXmlBytes);
        foreach (
            var file in (string[])
                [
                    Xml("2.0", $"<Data>{Digits}</Data>") + blanks,
                    $"<KeyFile{attributes}/>",
                    $"<Other{attributes}/>",
                    "<KeyFile>" + string.Concat(Enumerable.Repeat("<a>", 30_000)),
                    $"<!--{blanks}--><Other/>",
                ]
        )
        {
            using var content = new SecretBytes(Encoding.UTF8.GetBytes(file));
            var before = GC.GetAllocatedBytesForCurrentThread();
            Assert.Equal(
                DatabaseError.KeyFileTooLarge,
                Assert.Throws<KdbxException>(() => ReadKey(content)).Error
            );
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 20 << 20);
        }
        // What stands behind the root element of another file is never parsed.
        var other = Encoding.UTF8.GetBytes($"<Other>{blanks}{blanks}</Other>");
        Assert.Equal(SHA256.HashData(other), Key(other));
        var full = Xml("2.0", $"<Data>{Digits}</Data>");
        Assert.Equal(_key, Key(Encoding.UTF8.GetBytes(full + blanks[full.Length..])));
    }

    [Fact]
    public void A_cancel_ends_the_reading_of_a_key_file()
    {
        using var file = new SecretBytes(
            Encoding.UTF8.GetBytes(Xml("2.0", $"<Data>{Digits}</Data>"))
        );
        Assert.Throws<OperationCanceledException>(() =>
            KeyFile.ReadKey(file, new CancellationToken(true))
        );
    }

    [Fact]
    public void Dispose_clears_the_values_and_no_text_shows_them()
    {
        var database = MockDocument.Open(
            MockFile.Version4(
                MockFile.Wrap(
                    MockFile.Entry("<String><Key>k</Key><Value>mock value</Value></String>")
                )
            )
        );
        var value = database.Root.Group.Entries[0].Fields[0].Value!;
        Assert.Equal("(secret)", value.ToString());
        Assert.DoesNotContain(
            "mock value",
            $"{database.Root.Group.Entries[0].Fields[0]}",
            StringComparison.Ordinal
        );

        database.Dispose();

        Assert.Throws<ObjectDisposedException>(value.ToText);
        Assert.Equal(KeyDerivationFunction.AesKdf, database.Header.KeyDerivation.Function);
    }

    [Fact]
    public void Large_and_small_values_share_a_pool()
    {
        using var pool = new SecretPool(new Budget(new KdbxLimits(), default));
        using var buffer = new SecretBuffer();
        var values = new List<SecretValue>();
        int[] lengths = [0, 1, 16384, 16385, 60_000, 3, 70_000, 16384, 16384, 16384];
        foreach (var length in lengths)
        {
            buffer.GetSpan(length)[..length].Fill((byte)(values.Count + 1));
            buffer.Advance(length);
            values.Add(pool.Take(buffer, false));
            Assert.Equal(0, buffer.Length);
        }

        for (var i = 0; i < lengths.Length; i++)
        {
            Assert.Equal(lengths[i], values[i].Length);
            Assert.DoesNotContain(values[i].Bytes(), each => each != i + 1);
        }
        pool.Dispose();
        Assert.True(pool.IsCleared);
    }

    /// <summary>Bytes in the room count too: a read that fails halfway has written some.</summary>
    [Fact]
    public void A_buffer_clears_what_it_leaves()
    {
        using var buffer = new SecretBuffer();
        var first = buffer.GetSpan(10);
        first.Fill(1);
        buffer.Advance(10);
        buffer.GetSpan(1 << 19)[0] = 2;
        Assert.True(first.IndexOfAnyExcept((byte)0) < 0);

        Assert.Equal(1, buffer.Span[9]);
        var second = buffer.Span;
        buffer.Clear();
        Assert.True(second.IndexOfAnyExcept((byte)0) < 0);

        var room = buffer.GetSpan();
        room.Fill(3);
        buffer.Dispose();
        Assert.True(room.IndexOfAnyExcept((byte)0) < 0);
    }

    private static string Xml(string version, string key) =>
        "<?xml version=\"1.0\"?>\n<KeyFile><Meta><Version>"
        + $"{version}</Version></Meta><Key>{key}</Key></KeyFile>";

    private static byte[] Key(byte[] file)
    {
        using var content = new SecretBytes(file);
        using var key = ReadKey(content);
        return key.Span.ToArray();
    }

    private static SecretBytes ReadKey(SecretBytes content) =>
        KeyFile.ReadKey(content, TestContext.Current.CancellationToken);

    private static OpenResult Open(
        byte[] file,
        DatabaseCredentials credentials,
        KeyDerivationLimits limits
    ) =>
        Engine
            .Reader()
            .Open(
                new MemoryStream(file),
                credentials,
                limits,
                TestContext.Current.CancellationToken
            );

    /// <summary>
    /// Tells when the header is read. The derivation is what comes next, and it reads nothing.
    /// </summary>
    private sealed class SignalStream(byte[] file) : MemoryStream(file)
    {
        private readonly TaskCompletionSource _read = new(
            TaskCreationOptions.RunContinuationsAsynchronously
        );

        private readonly long _end = HeaderEnd(file);

        internal Task HeaderRead => _read.Task;

        public override int Read(Span<byte> buffer)
        {
            var count = base.Read(buffer);
            if (Position >= _end)
            {
                _read.TrySetResult();
            }
            return count;
        }

        private static long HeaderEnd(byte[] file)
        {
            using var stream = new MemoryStream(file);
            Assert.IsType<InspectResult.Header>(Engine.Reader().Inspect(stream, default));
            return stream.Position;
        }
    }
}
