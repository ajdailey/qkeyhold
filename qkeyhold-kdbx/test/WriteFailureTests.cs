using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Crypto;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;
using QKeyhold.Kdbx.Xml;

namespace QKeyhold.Kdbx.Tests;

/// <summary>A save that ends early leaves nothing that opens, and no secret behind.</summary>
public sealed class WriteFailureTests
{
    /// <summary>
    /// The stream fails after each number of bytes. What it holds then never opens, so a caller that
    /// forgot to look at the exception could not take it for a database.
    /// </summary>
    [Theory]
    [InlineData("keepass-40-chacha-argon2d-plain.kdbx")]
    [InlineData("keepass-40-aes-argon2d-plain.kdbx")]
    [InlineData("keepass-40-aes-argon2d-password.kdbx")]
    public void A_failing_stream_leaves_no_database(string name)
    {
        using var database = Fixture.Open(name, Fixture.Password);
        using var key = Saved.Key();
        // Compressed, the length of a file differs by some bytes each time; the plain one has the end.
        var length =
            Saved.Write(database, key).File.Length - (database.Header.IsCompressed ? 200 : 0);
        using var credentials = Fixture.Credentials(Fixture.Password);

        for (var left = 0; left < length; left += left < 400 || left > length - 80 ? 1 : 97)
        {
            using var target = new StopStream(left, () => throw new IOException("Full."));
            Assert.Throws<IOException>(() =>
                new KdbxWriter().Write(
                    database,
                    target,
                    key,
                    false,
                    TestContext.Current.CancellationToken
                )
            );
            var file = target.ToArray();
            Assert.InRange(file.Length, 0, left);
            Assert.IsNotType<OpenResult.Opened>(Fixture.Open(file, credentials));
        }

        // The database is as before and can be written.
        using var again = Saved.Reopened(database);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>Canceled at each write to the target, of which a large file has many.</summary>
    [Fact]
    public void A_canceled_write_leaves_no_database()
    {
        using var database = Large();
        using var key = Saved.Key();
        var length = Saved.Write(database, key).File.Length;
        using var credentials = Fixture.Credentials(Fixture.Password);
        var canceled = 0;
        foreach (var left in (int[])[0, 100, 300, 1 << 20, 2 << 20, length - 40])
        {
            using var source = new CancellationTokenSource();
            using var target = new StopStream(left, source.Cancel);
            try
            {
                new KdbxWriter().Write(database, target, key, false, source.Token);
                Assert.Fail("Not canceled.");
            }
            catch (OperationCanceledException)
            {
                canceled++;
            }
            Assert.IsNotType<OpenResult.Opened>(Fixture.Open(target.ToArray(), credentials));
        }
        Assert.Equal(6, canceled);
    }

    [Fact]
    public void A_canceled_token_writes_nothing_and_derives_no_key()
    {
        using var database = Large();
        using var key = Saved.Key();
        using var credentials = Fixture.Credentials(Fixture.Password);
        var canceled = new CancellationToken(canceled: true);
        using var target = new MemoryStream();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new KdbxWriter().Write(database, target, key, false, canceled)
        );
        Assert.IsNotType<OpenResult.Opened>(Fixture.Open(target.ToArray(), credentials));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new KdbxWriter().DeriveKey(credentials, database.Header.KeyDerivation, canceled)
        );
    }

    /// <summary>
    /// The database is disposed while a value is on its way. The file has every value, or the write
    /// ends with a typed error; it never has zeros.
    /// </summary>
    [Fact]
    public void A_dispose_during_a_write_gives_no_file_of_zeros()
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        var seen = new HashSet<bool>();
        // Sizes behind the last value, so that one dispose comes too late to matter.
        foreach (var left in (int[])[0, 200, 1 << 20, 2 << 20, int.MaxValue])
        {
            using var expected = Large();
            var database = Large();
            using var key = Saved.Key();
            using var target = new StopStream(left, database.Dispose);
            var result = new KdbxWriter().Write(
                database,
                target,
                key,
                false,
                TestContext.Current.CancellationToken
            );
            database.Dispose();
            seen.Add(result is WriteResult.Written);
            if (result is WriteResult.Written)
            {
                using var again = Fixture.Opened(Fixture.Open(target.ToArray(), credentials));
                Assert.Equal(Text(expected), Text(again));
            }
            else
            {
                Assert.Equal(new WriteResult.Refused(WriteError.Closed), result);
                Assert.IsNotType<OpenResult.Opened>(Fixture.Open(target.ToArray(), credentials));
            }
        }
        Assert.Equal(2, seen.Count);
    }

    [Fact]
    public void A_disposed_key_writes_nothing_that_opens()
    {
        using var database = Large();
        var key = Saved.Key();
        key.Dispose();
        using var target = new MemoryStream();

        Assert.Throws<ObjectDisposedException>(() =>
            new KdbxWriter().Write(
                database,
                target,
                key,
                false,
                TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(0, target.Length);
    }

    [Fact]
    public void A_disposed_database_is_not_written()
    {
        var database = Large();
        database.Dispose();
        Assert.Equal(WriteError.Closed, Saved.Refusal(database));
    }

    /// <summary>A second use would read a model that is being changed.</summary>
    [Fact]
    public void A_database_in_use_is_not_written()
    {
        using var database = Large();
        using var key = Saved.Key();
        using (database.Use())
        {
            Assert.Throws<InvalidOperationException>(() => Saved.Write(database, key));
            Assert.Throws<InvalidOperationException>(() =>
                Mock.Editor(database).AddGroup(database.Root.Group, "a")
            );
        }
        Assert.IsType<WriteResult.Written>(Saved.Write(database, key).Result);
    }

    [Fact]
    public void Every_stage_clears_its_buffers_after_a_failure()
    {
        using var key = new SecretBytes(new byte[32]);
        using var keys = new DatabaseKeys(new byte[32], key);
        foreach (var isAes in (bool[])[true, false])
        {
            using var target = new StopStream(100, () => throw new IOException("Full."));
            using var blocks = new HmacBlockWriter(target, keys, CancellationToken.None);
            using var aes = Aes.Create();
#pragma warning disable CA5401 // A mock without a secret.
            EncryptionStream encryption = isAes
                ? new AesEncryptionStream(blocks, aes.CreateEncryptor(new byte[32], new byte[16]))
                : new ChaCha20EncryptionStream(
                    blocks,
                    StreamCipher.ChaCha20(new byte[32], new byte[12])
                );
#pragma warning restore CA5401
            using (encryption)
            {
                encryption.Write([1, 2, 3]);
                Assert.False(encryption.IsCleared);
                Assert.Throws<IOException>(() => encryption.Write(new byte[3 << 20]));
            }
            Assert.True(encryption.IsCleared);
        }
    }

    [Fact]
    public void The_document_and_its_buffer_are_cleared()
    {
        using var target = new MemoryStream();
        using var key = new SecretBytes(new byte[32]);
        using var keys = new DatabaseKeys(new byte[32], key);
        using var blocks = new HmacBlockWriter(target, keys, CancellationToken.None);
        using var pool = new SecretPool(new Budget(new KdbxLimits(), CancellationToken.None));
        using var bytes = new SecretBuffer();
        bytes.GetSpan(100)[..100].Fill(1);
        bytes.Advance(100);
        using var output = new ContentOutput(
            blocks,
            new Budget(new KdbxLimits(), CancellationToken.None)
        );
        using var cipher = StreamCipher.ChaCha20(new byte[32], new byte[12]);
        using var document = new XmlOutput(output, cipher);
        document.Value("Value"u8, pool.Take(bytes, isProtected: true));
        Assert.False(output.IsCleared);
        Assert.False(document.IsCleared);

        document.Dispose();
        output.Dispose();

        Assert.True(output.IsCleared);
        Assert.True(document.IsCleared);
    }

    /// <summary>
    /// A value taken while another thread disposes the pool is refused or cleared. It must not stay in
    /// memory behind a disposed database.
    /// </summary>
    [Fact]
    public async Task A_value_taken_during_a_dispose_is_cleared_or_refused()
    {
        for (var i = 0; i < 300; i++)
        {
            var pool = new SecretPool(new Budget(new KdbxLimits(), CancellationToken.None));
            using var start = new Barrier(2);
            var taker = Task.Run(
                () =>
                {
                    var values = new List<SecretValue>();
                    using var bytes = new SecretBuffer();
                    bytes.GetSpan(100)[..100].Fill(1);
                    bytes.Advance(100);
                    start.SignalAndWait(TestSettings.Bound);
                    try
                    {
                        while (true)
                        {
                            values.Add(pool.Take(bytes, isProtected: true));
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        return values;
                    }
                },
                TestContext.Current.CancellationToken
            );
            start.SignalAndWait(TestSettings.Bound, TestContext.Current.CancellationToken);
            pool.Dispose();
            var values = await taker.WaitAsync(
                TestSettings.Bound,
                TestContext.Current.CancellationToken
            );
            // The dispose met the last ones. A busy computer makes millions, too many for exceptions.
            Assert.All(values.TakeLast(10), value =>
                Assert.Throws<ObjectDisposedException>(() => value.Read(_ => 0))
            );
            Assert.True(pool.IsCleared);
        }
    }

    /// <summary>A database whose values fill some blocks.</summary>
    private static KdbxDatabase Large()
    {
        var database = Mock.New();
        database.MarkSaved(database.Header with { IsCompressed = false });
        var editor = Mock.Editor(database);
        for (var i = 0; i < 30; i++)
        {
            Mock.Entry(
                editor,
                database.Root.Group,
                ("Title", $"Entry {i}", false),
                ("Password", new string((char)('a' + (i % 20)), 100_000), true)
            );
        }
        return database;
    }

    private static string[] Text(KdbxDatabase database) =>
        [
            .. database.Root.Group.Entries.SelectMany(entry =>
                entry.Fields.Select(field => field.Value.Text())
            ),
        ];

    /// <summary>Takes a number of bytes, then runs a function before each write.</summary>
    private sealed class StopStream(int room, Action stop) : MemoryStream
    {
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (Length + buffer.Length > room)
            {
                stop();
            }
            // The one for spans calls the other of a derived class, which is this one again.
            base.Write(buffer.ToArray(), 0, buffer.Length);
        }

        public override void Write(byte[] buffer, int offset, int count) =>
            Write(buffer.AsSpan(offset, count));
    }

    /// <summary>
    /// The last step can fail behind a whole file, so the caller goes by the result, not by the target.
    /// </summary>
    [Fact]
    public void A_flush_that_fails_is_no_written_file()
    {
        using var database = Large();
        using var key = Saved.Key();
        using var target = new FlushStream();
        Assert.Throws<IOException>(() =>
            new KdbxWriter().Write(
                database,
                target,
                key,
                false,
                TestContext.Current.CancellationToken
            )
        );
        using var again = MockDocument.Open(target.ToArray());
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>
    /// The key is disposed while a write begins. There is no file, or one of the whole key: a file of a
    /// part of it, or of zeros, would be lost for the user.
    /// </summary>
    [Fact]
    public async Task A_key_disposed_during_a_write_gives_no_file_nobody_opens()
    {
        using var database = Mock.New();
        using var start = new Barrier(2);
        for (var i = 0; i < 300; i++)
        {
            var key = Saved.Key();
            var write = Task.Run(
                () =>
                {
                    start.SignalAndWait(TestSettings.Bound);
                    try
                    {
                        return Saved.Write(database, key).File;
                    }
                    catch (ObjectDisposedException)
                    {
                        // The dispose came first, so there is no file.
                        return null;
                    }
                },
                TestContext.Current.CancellationToken
            );
            start.SignalAndWait(TestSettings.Bound, TestContext.Current.CancellationToken);
            Thread.SpinWait(i * 20);
            key.Dispose();
            if (
                await write.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken) is
                { } file
            )
            {
                using var again = MockDocument.Open(file);
            }
        }
    }

    /// <summary>Fails when it is flushed, with all bytes in it.</summary>
    private sealed class FlushStream : MemoryStream
    {
        public override void Flush() => throw new IOException("Full.");
    }
}
