using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// A cancel or a failure while the content expands. The rest is read then, because only the end of the data
/// lets the native memory of the expansion be overwritten.
/// </summary>
public sealed class GzipEndTests : IDisposable
{
    private const int Entries = 2000;

    private const string FolderName = "QKEYHOLD_TEST_GZIP";

    /// <summary>Several files, because other work of the runtime can write over what is left.</summary>
    private const int Files = 5;

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(nameof(Canceled_at_the_start))]
    [InlineData(nameof(Canceled_in_the_middle))]
    [InlineData(nameof(Canceled_right_before_the_end))]
    [InlineData(nameof(Failed_in_the_document))]
    public async Task Nothing_of_the_content_stays_in_native_memory(string way)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux shows a program its own memory.");
        await RunAsync(way, way == nameof(Failed_in_the_document) ? "<Notes></Note>" : "", 4);
    }

    private async Task RunAsync(string way, string inTheMiddle, int major)
    {
        for (var i = 0; i < Files; i++)
        {
            // Not in the other process, where the compression would leave the titles too.
            var titles = Titles();
            File.WriteAllBytes(_folder.File($"{i}.kdbx"), Build(titles, inTheMiddle, major));
            byte[] inverted = [.. titles.SelectMany(each => each)];
            MemorySearch.Invert(inverted);
            File.WriteAllBytes(_folder.File($"{i}.titles"), inverted);
        }

        var (code, text) = await ChildTest.RunAsync(
            typeof(GzipEndTests),
            way,
            (FolderName, _folder.Path)
        );

        Assert.True(code == 0, text);
        Assert.Contains("Failed: 0", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Total: 0", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task A_cancel_in_a_block_leaves_nothing_either(int major)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux shows a program its own memory.");
        await RunAsync(nameof(Canceled_in_a_block), "", major);
    }

    [Theory]
    [InlineData(nameof(Failed_in_a_save))]
    [InlineData(nameof(Canceled_in_a_save))]
    [InlineData(nameof(Read_in_small_parts))]
    public async Task Saves_and_small_contents_leave_nothing(string way)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux shows a program its own memory.");
        await RunAsync(way, "", 4);
    }

    [Fact(Explicit = true)]
    public void Canceled_in_a_block() =>
        Search(
            (file, _, cancel) =>
            {
                // In the middle of a block, of which one read gives a part.
                using var source = new CancelStream(file, file.Length / 2, cancel, 1000);
                Assert.ThrowsAny<OperationCanceledException>(() => Open(source, cancel, 0));
                // A cancel in the block would have lost bytes, and the rest been refused.
                Assert.Equal(source.Length, source.Position);
            }
        );

    [Fact(Explicit = true)]
    public void Failed_in_a_save() =>
        Search(
            (_, inverted, _) =>
                Assert.Throws<IOException>(() => Save(Plain(inverted), new IOException()))
        );

    /// <summary>As attachments.</summary>
    [Fact(Explicit = true)]
    public void Read_in_small_parts() =>
        Search(
            (_, inverted, _) =>
            {
                using var buffers = new GzipBuffers();
                foreach (var part in Plain(inverted).Chunk(1 << 12))
                {
                    // Not compressed here, which would leave the part too.
                    using var source = new MemoryStream(Stored(part));
                    using var stream = new GzipContentStream(
                        source,
                        new Budget(new KdbxLimits(), CancellationToken.None),
                        buffers
                    );
                    var content = new byte[part.Length + 1];
                    Assert.Equal(part.Length, stream.ReadAtLeast(content, content.Length, false));
                }
            }
        );

    /// <summary>A gzip member with one stored block.</summary>
    private static byte[] Stored(byte[] content) =>
        [
            .. (byte[])[0x1F, 0x8B, 8, 0, 0, 0, 0, 0, 0, 0xFF, 1],
            .. BitConverter.GetBytes((ushort)content.Length),
            .. BitConverter.GetBytes((ushort)~content.Length),
            .. content,
            .. BitConverter.GetBytes(~Crc32.Add(Crc32.Start, content)),
            .. BitConverter.GetBytes(content.Length),
        ];

    /// <summary>A source that fails cannot be read to its end. Zeros in its place are the best there is.</summary>
    [Fact]
    public void A_source_that_fails_is_followed_by_zeros()
    {
        var data = MockFile.Compress(RandomNumberGenerator.GetBytes(100_000));
        using var source = new FailingSource(data);
        using var buffers = new GzipBuffers();
        var budget = new Budget(new KdbxLimits(), CancellationToken.None);
        var stream = new GzipContentStream(source, budget, buffers);
        Assert.Throws<IOException>(() => stream.CopyTo(Stream.Null));
        var calls = stream.Calls;

        stream.Dispose();

        Assert.NotEqual(calls, stream.Calls);
        Assert.False(buffers.Rest.AsSpan().ContainsAnyExcept((byte)0));
    }

    [Fact(Explicit = true)]
    public void Canceled_in_a_save() =>
        Search(
            (_, inverted, _) =>
                Assert.Throws<OperationCanceledException>(() =>
                    Save(Plain(inverted), new OperationCanceledException())
                )
        );

    [Fact(Explicit = true)]
    public void Canceled_at_the_start() => Search(1);

    [Fact(Explicit = true)]
    public void Canceled_in_the_middle() => Search(Entries / 2);

    [Fact(Explicit = true)]
    public void Canceled_right_before_the_end() => Search(Entries);

    [Fact(Explicit = true)]
    public void Failed_in_the_document() => Search((int?)null);

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public void The_rest_is_read_while_there_is_time(int seconds, bool isRead)
    {
        using var source = new MemoryStream(
            MockFile.Compress(RandomNumberGenerator.GetBytes(1 << 20))
        );
        using var cancel = new CancellationTokenSource();
        var limits = new KdbxLimits
        {
            Clock = new ManualClock { Step = TimeSpan.FromSeconds(seconds) },
        };
        using var buffers = new GzipBuffers();
        var stream = new GzipContentStream(source, new Budget(limits, cancel.Token), buffers);
        Assert.NotEqual(0, stream.Read(new byte[100]));
        cancel.Cancel();

        stream.Dispose();

        Assert.Equal(isRead, source.Position == source.Length);
    }

    [Fact]
    public void The_rest_is_read_up_to_the_limit_of_the_content()
    {
        using var source = new MemoryStream(
            MockFile.Compress(RandomNumberGenerator.GetBytes(1 << 20))
        );
        var limits = new KdbxLimits { ExpandedBytes = 1 << 18, Clock = new ManualClock() };
        using var buffers = new GzipBuffers();
        var stream = new GzipContentStream(
            source,
            new Budget(limits, CancellationToken.None),
            buffers
        );
        Assert.NotEqual(0, stream.Read(new byte[100]));

        stream.Dispose();

        Assert.InRange(source.Position, 1 << 18, 1 << 19);
    }

    /// <summary>A block is read to its end after a cancel, but not for longer than the time.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void A_cancel_is_reported_as_one(int seconds)
    {
        using var cancel = new CancellationTokenSource();
        var limits = new KdbxLimits
        {
            Clock = new ManualClock { Step = TimeSpan.FromSeconds(seconds) },
        };
        var reader = new KdbxReader(Engine.Argon2, new CancelingCiphers(cancel, 5), limits);
        using var credentials = Fixture.Credentials(Fixture.Password);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            reader.Open(
                new MemoryStream(Build(Titles())),
                credentials,
                KeyDerivationLimits.Default,
                cancel.Token
            )
        );
    }

    /// <summary>Opens each file and looks for its titles.</summary>
    /// <param name="canceledAt">The protected value that cancels, or null for the broken document.</param>
    private static void Search(int? canceledAt) =>
        Search(
            (file, _, cancel) =>
            {
                using var source = new MemoryStream(file);
                if (canceledAt is { } value)
                {
                    Assert.ThrowsAny<OperationCanceledException>(() => Open(source, cancel, value));
                }
                else
                {
                    Assert.Equal(
                        DatabaseError.InvalidContent,
                        Assert.IsType<OpenResult.Refused>(Open(source, cancel, 0)).Error
                    );
                }
            }
        );

    /// <summary>Uses each file and looks for its titles.</summary>
    /// <param name="use">Gets a file, its titles inverted, and what cancels.</param>
    private static void Search(Action<byte[], byte[], CancellationTokenSource> use)
    {
        var folder = Environment.GetEnvironmentVariable(FolderName)!;
        List<string> found = [];
        for (var i = 0; i < Files; i++)
        {
            var inverted = File.ReadAllBytes(Path.Combine(folder, $"{i}.titles"));
            using var cancel = new CancellationTokenSource();

            use(File.ReadAllBytes(Path.Combine(folder, $"{i}.kdbx")), inverted, cancel);

            found.AddRange(
                MemorySearch.FindNative([.. inverted.Chunk(32)]).Select(each => $"File {i}: {each}")
            );
        }
        Assert.True(found.Count == 0, $"{found.Count} titles:\n{string.Join('\n', found)}");
    }

    private static byte[] Plain(byte[] inverted)
    {
        byte[] titles = [.. inverted];
        MemorySearch.Invert(titles);
        return titles;
    }

    private static OpenResult Open(Stream source, CancellationTokenSource cancel, int canceledAt)
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        return new KdbxReader(
            Engine.Argon2,
            new CancelingCiphers(cancel, canceledAt),
            new KdbxLimits { Clock = new ManualClock() }
        ).Open(source, credentials, KeyDerivationLimits.Default, cancel.Token);
    }

    private static void Save(byte[] titles, Exception end)
    {
        using var target = new FailingStream(titles.Length / 4, end);
        using var writer = new GzipWriter(target);
        foreach (var title in titles.Chunk(32))
        {
            writer.Write(title);
        }
    }

    private static List<byte[]> Titles() =>
        [
            .. Enumerable
                .Range(0, Entries)
                .Select(_ => Encoding.ASCII.GetBytes(RandomNumberGenerator.GetHexString(32))),
        ];

    /// <summary>A compressed file; <paramref name="inTheMiddle"/> stands between its entries.</summary>
    private static byte[] Build(List<byte[]> titles, string inTheMiddle = "", int major = 4)
    {
        var entries = titles.Select(title =>
            MockFile.Entry(
                $"<String><Key>Title</Key><Value>{Encoding.ASCII.GetString(title)}</Value></String>"
                    + "<String><Key>Password</Key><Value Protected=\"True\">{p:mock}</Value></String>"
            )
        );
        var file = new MockFile
        {
            Major = major,
            Minor = major == 3 ? 1 : 0,
            IsCompressed = true,
            // One read of the file never gives a whole block, and the cancel is not in the first.
            BlockSize = 20_000,
            Document = MockFile.Wrap(
                string.Concat(entries.Take(Entries / 2))
                    + inTheMiddle
                    + string.Concat(entries.Skip(Entries / 2)),
                major == 3 ? "<HeaderHash>{hash}</HeaderHash>" : ""
            ),
        };
        return (major == 3 ? file.WithFields3() : file.WithFields4()).Build();
    }

    /// <summary>Fails in the middle.</summary>
    private sealed class FailingSource(byte[] data) : ReadOnlyStream
    {
        private int _position;

        public override int Read(Span<byte> buffer)
        {
            var count = Math.Min(buffer.Length, (data.Length / 2) - _position);
            if (count == 0)
            {
                throw new IOException();
            }
            data.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }
    }

    /// <summary>Fails once it has got so many bytes.</summary>
    private sealed class FailingStream(int bytes, Exception end) : WriteOnlyStream
    {
        private int _left = bytes;

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            _left -= buffer.Length;
            if (_left < 0)
            {
                throw end;
            }
        }

        internal override void Complete() { }
    }
}
