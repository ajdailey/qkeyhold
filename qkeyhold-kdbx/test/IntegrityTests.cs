using System.Diagnostics;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Damaged and hostile files: each is a typed error, and none costs much.</summary>
public sealed class IntegrityTests
{
    /// <summary>Small enough for a test of every byte.</summary>
    private static readonly string _document = MockFile.Wrap(
        MockFile.Entry(
            "<String><Key>Password</Key><Value Protected=\"True\">{p:mock}</Value></String>"
        ),
        "<HeaderHash>{hash}</HeaderHash>"
    );

    [Fact]
    public void A_wrong_key_and_a_damaged_file_differ_in_version_4()
    {
        var file = MockFile.Version4().Build();

        Assert.Equal(DatabaseError.WrongKey, Fixture.Refusal(file, "other"));
        file[^50] ^= 1;
        Assert.Equal(DatabaseError.DamagedContent, Fixture.Refusal(file));
    }

    [Fact]
    public void Version_3_cannot_tell_a_wrong_key_from_damage()
    {
        var file = MockFile.Version3().Build();

        Assert.Equal(DatabaseError.WrongKeyOrDamaged, Fixture.Refusal(file, "other"));
    }

    [Theory]
    [InlineData("keepass-31-aes-aeskdf-both.kdbx", DatabaseError.WrongKeyOrDamaged)]
    [InlineData("keepass-41-chacha-argon2id-both.kdbx", DatabaseError.WrongKey)]
    public void Both_parts_of_the_credentials_count(string name, DatabaseError error)
    {
        Assert.Equal(error, Fixture.Refusal(Fixture.Read(name)));
        using var keyOnly = Fixture.Credentials(null, Fixture.KeyFile);
        Assert.Equal(new OpenResult.Refused(error), Fixture.Open(Fixture.Read(name), keyOnly));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void A_file_cut_at_any_byte_is_refused(int major)
    {
        var file = Small(major);
        for (var length = 0; length < file.Length; length++)
        {
            // Which error it is depends on the place; that it is one is what counts.
            Assert.True(
                Fixture.Refusal(file[..length])
                    is DatabaseError.NotADatabase
                        or DatabaseError.Truncated
                        or DatabaseError.DamagedContent
                        or DatabaseError.WrongKeyOrDamaged,
                $"{length} bytes"
            );
        }
    }

    /// <summary>
    /// KDBX 4 authenticates every byte. In 3.1 the header hash stands in the document, so a change
    /// in the header can end in any error, and one in the encrypted tail in a wrong hash.
    /// </summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void A_changed_byte_at_any_place_is_refused(int major)
    {
        var file = Small(major);
        for (var at = 0; at < file.Length; at++)
        {
            foreach (var change in (byte[])[1, 0x80, 0xFF])
            {
                file[at] ^= change;
                using var credentials = Fixture.Credentials(Fixture.Password);
                var result = Fixture.Open(file, credentials);
                file[at] ^= change;
                Assert.True(
                    result is OpenResult.Refused or OpenResult.OverLimit,
                    $"byte {at}, change {change}"
                );
            }
        }
    }

    [Fact]
    public void Random_changes_and_random_files_are_refused()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        var left = TestSettings.FuzzBytes;
        byte[][] files = [Small(3), Small(4), Content(3), Content(4)];
        while (left > 0)
        {
            var file = Change(random, files[random.Next(files.Length)]);
            left -= file.Length;
            Check(file, $"seed {TestSettings.FuzzSeed}, {left} bytes left");
        }
    }

    /// <summary>The checksums are valid here, so the changes reach the inner header and the XML.</summary>
    [Fact]
    public void Random_changes_below_the_checksums_are_no_other_exception()
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        for (var left = TestSettings.FuzzBytes / 4; left > 0; )
        {
            var isCompressed = random.Next(2) == 0;
            var major = random.Next(3, 5);
            var file = (
                major == 3
                    ? new MockFile
                    {
                        Major = 3,
                        Minor = 1,
                        Document = _document,
                        IsCompressed = isCompressed,
                        ChangeContent = content => Change(random, content),
                    }.WithFields3()
                    : new MockFile
                    {
                        Document = _document,
                        IsCompressed = isCompressed,
                        ChangeContent = content => Change(random, content),
                    }.WithFields4()
            ).Build();
            left -= file.Length;
            Check(file, $"seed {TestSettings.FuzzSeed}, {left} bytes left");
        }
    }

    [Fact]
    public void Blocks_out_of_order_are_refused()
    {
        foreach (var major in (int[])[3, 4])
        {
            Assert.Equal(
                DatabaseError.DamagedContent,
                Refusal(major, blocks => (blocks[0], blocks[1]) = (blocks[1], blocks[0]))
            );
            Assert.Equal(
                DatabaseError.DamagedContent,
                Refusal(major, blocks => blocks.RemoveAt(0))
            );
            Assert.Equal(
                DatabaseError.DamagedContent,
                Refusal(major, blocks => blocks.Insert(1, blocks[0]))
            );
            // Without the last block the document can be whole, and the end is still missing.
            Assert.Equal(
                DatabaseError.Truncated,
                Refusal(major, blocks => blocks.RemoveAt(blocks.Count - 1))
            );
        }
    }

    [Theory]
    [InlineData(-1, DatabaseError.DamagedContent)]
    [InlineData(int.MinValue, DatabaseError.DamagedContent)]
    [InlineData(int.MaxValue, DatabaseError.TooLarge)]
    [InlineData(256 << 20, DatabaseError.Truncated)]
    [InlineData(0, DatabaseError.DamagedContent)]
    public void A_wrong_block_size_costs_no_memory(int size, DatabaseError error)
    {
        var before = GC.GetTotalAllocatedBytes();

        Assert.Equal(
            error,
            Refusal(4, blocks => BitConverter.GetBytes(size).CopyTo(blocks[0], 32))
        );
        Assert.Equal(
            error,
            Refusal(3, blocks => BitConverter.GetBytes(size).CopyTo(blocks[0], 36))
        );

        // Other tests run at the same time, so the bound is far below the size and no closer.
        Assert.InRange(GC.GetTotalAllocatedBytes() - before, 0, 200L << 20);
    }

    [Fact]
    public void Data_behind_the_end_opens_for_reading()
    {
        Assert.Equal(
            [ReadOnlyReason.TrailingData],
            MockDocument.Reasons(
                new MockFile { ChangeBlocks = blocks => blocks.Add([1]) }.WithFields4()
            )
        );
        Assert.Equal(
            [ReadOnlyReason.TrailingData],
            MockDocument.Reasons(
                new MockFile
                {
                    Major = 3,
                    Minor = 1,
                    Document = MockFile.Wrap("", "<HeaderHash>{hash}</HeaderHash>"),
                    ChangeBlocks = blocks => blocks.Add([1]),
                }.WithFields3()
            )
        );
    }

    /// <summary>A block that is no multiple of 16 bytes has valid checksums and no valid padding.</summary>
    [Fact]
    public void Wrong_padding_is_a_typed_error()
    {
        var file = MockFile.Version3().Build();
        Assert.Equal(DatabaseError.DamagedContent, Fixture.Refusal(file[..^1]));
        file[^17] ^= 0xFF;
        Assert.Equal(DatabaseError.DamagedContent, Fixture.Refusal(file));
    }

    /// <summary>40 MB of zeros in 40 KB, against a limit of 1 MiB.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void A_gzip_bomb_ends_at_the_limit(int major)
    {
        var document = Encoding.ASCII.GetBytes("<KeePassFile>" + new string(' ', 40_000_000));
        var file =
            major == 3
                ? new MockFile
                {
                    Major = 3,
                    Minor = 1,
                    IsCompressed = true,
                    RawDocument = document,
                }.WithFields3()
                : new MockFile { IsCompressed = true, RawDocument = document }.WithFields4();

        Assert.Equal(
            DatabaseError.TooLarge,
            Limited(file, new KdbxLimits { ExpandedBytes = 1 << 20 })
        );
    }

    [Fact]
    public void A_compressed_attachment_counts_as_expanded()
    {
        var bomb = Convert.ToBase64String(MockFile.Compress(new byte[40_000_000]));
        var file = MockFile.Version3(
            MockFile.Wrap(
                "",
                $"<HeaderHash>{{hash}}</HeaderHash><Binaries><Binary ID=\"0\" Compressed=\"True\">{bomb}</Binary></Binaries>"
            )
        );

        Assert.Equal(
            DatabaseError.TooLarge,
            Limited(file, new KdbxLimits { ExpandedBytes = 1 << 20 })
        );
    }

    /// <summary>Above the 4 MiB of one step of the parser, which has read all of it before.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_large_attachment_opens(bool isCompressed)
    {
        var content = new SeededRandom(1).Bytes(5 << 20);
        var text = Convert.ToBase64String(isCompressed ? MockFile.Compress(content) : content);
        var file = MockFile.Version3(
            MockFile.Wrap(
                MockFile.Entry("<Binary><Key>a</Key><Value Ref=\"0\"/></Binary>"),
                "<HeaderHash>{hash}</HeaderHash><Binaries>"
                    + $"<Binary ID=\"0\" Compressed=\"{isCompressed}\">{text}</Binary></Binaries>"
            )
        );

        using var database = MockDocument.Open(file);

        Assert.Empty(database.ReadOnlyReasons);
        Assert.True(database.Attachments[0].Bytes().AsSpan().SequenceEqual(content));
    }

    /// <summary>The checksum and the length at the end count too.</summary>
    [Fact]
    public void Compressed_content_that_is_cut_or_no_gzip_is_refused()
    {
        foreach (var cut in (int[])[1, 8, 9, 40, 60, 100])
        {
            var file = new MockFile
            {
                IsCompressed = true,
                ChangeContent = content => content[..^cut],
            }.WithFields4();
            Assert.Equal(DatabaseError.InvalidContent, Fixture.Refusal(file.Build()));
        }
        Assert.Equal(
            DatabaseError.InvalidContent,
            Fixture.Refusal(
                new MockFile { IsCompressed = true, ChangeContent = _ => new byte[100] }
                    .WithFields4()
                    .Build()
            )
        );
    }

    /// <summary>.NET ends without an error where compressed data ends too early.</summary>
    [Fact]
    public void A_cut_attachment_is_never_shortened_silently()
    {
        var whole = MockFile.Compress(
            Encoding.ASCII.GetBytes(string.Join(' ', Enumerable.Range(0, 5000)))
        );
        for (var length = 1; length < whole.Length; length += length < whole.Length - 20 ? 97 : 1)
        {
            var file = MockFile.Version3(
                MockFile.Wrap(
                    "",
                    "<HeaderHash>{hash}</HeaderHash><Binaries><Binary ID=\"0\" Compressed=\"True\">"
                        + $"{Convert.ToBase64String(whole[..length])}</Binary></Binaries>"
                )
            );
            Assert.Equal(DatabaseError.InvalidContent, Fixture.Refusal(file.Build()));
        }
    }

    /// <summary>A bound on the slowest of these files keeps an endless loop out of the gate.</summary>
    private static void Check(byte[] file, string message)
    {
        var watch = Stopwatch.StartNew();
        using var credentials = Fixture.Credentials(Fixture.Password);
        try
        {
            var result = Fixture.Open(file, credentials);
            if (result is OpenResult.Opened(var database, var key))
            {
                key.Dispose();
                database.Dispose();
            }
        }
        catch (Exception e)
        {
            throw new InvalidOperationException(message, e);
        }
        Assert.True(watch.Elapsed < TestSettings.Bound, message);
    }

    /// <summary>One to four changes: a byte, a cut, a part twice, or a number of all ones.</summary>
    private static byte[] Change(SeededRandom random, byte[] original)
    {
        List<byte> file = [.. original];
        for (var changes = random.Next(1, 5); changes > 0 && file.Count > 8; changes--)
        {
            var at = random.Next(file.Count - 4);
            var length = random.Next(1, Math.Min(64, file.Count - at));
            switch (random.Next(5))
            {
                case 0:
                    file[at] = (byte)random.Next(256);
                    break;
                case 1:
                    file.RemoveRange(at, length);
                    break;
                case 2:
                    file.InsertRange(at, file.GetRange(at, length));
                    break;
                case 3:
                    file.InsertRange(at, random.Bytes(length));
                    break;
                default:
                    for (var i = 0; i < 4; i++)
                    {
                        file[at + i] = 0xFF;
                    }
                    break;
            }
        }
        return [.. file];
    }

    private static DatabaseError Limited(MockFile file, KdbxLimits limits)
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        return Assert
            .IsType<OpenResult.Refused>(
                Fixture.Open(file.Build(), credentials, Engine.Reader(limits))
            )
            .Error;
    }

    private static DatabaseError Refusal(int major, Action<List<byte[]>> change) =>
        Fixture.Refusal(
            (
                major == 3
                    ? new MockFile
                    {
                        Major = 3,
                        Minor = 1,
                        Document = _document,
                        ChangeBlocks = change,
                    }.WithFields3()
                    : new MockFile { Document = _document, ChangeBlocks = change }.WithFields4()
            ).Build()
        );

    private static byte[] Small(int major) =>
        (major == 3 ? MockFile.Version3(_document) : MockFile.Version4(_document)).Build();

    private static byte[] Content(int major) =>
        Fixture.Read(
            major == 3
                ? "keepass-31-aes-aeskdf-password.kdbx"
                : "keepass-41-aes-aeskdf-password.kdbx"
        );
}
