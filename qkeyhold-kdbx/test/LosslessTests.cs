using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// An empty list of reasons means that a save loses nothing, so what the model cannot hold is
/// refused or flagged. And a cancel ends the reading in each part of a file.
/// </summary>
public sealed class LosslessTests
{
    /// <summary>The parser would read each as the shorter or the nearest valid one.</summary>
    [Theory]
    [InlineData("QUJDR")]
    [InlineData("QUJD=")]
    [InlineData("QUI=QUI=")]
    [InlineData("AQ")]
    [InlineData("A")]
    [InlineData("=")]
    [InlineData("QUJD*")]
    [InlineData("QU-_")]
    public void Base64_with_other_characters_is_refused(string text)
    {
        Assert.Equal(DatabaseError.InvalidContent, Refusal(Value(text)));
        Assert.Equal(
            DatabaseError.InvalidContent,
            Refusal(MockFile.Entry($"<Binary><Key>f</Key><Value>{text}</Value></Binary>"))
        );
        Assert.Equal(
            DatabaseError.InvalidContent,
            Refusal("", $"<CustomIcons><Icon><Data>{text}</Data></Icon></CustomIcons>")
        );
    }

    [Theory]
    [InlineData("QUJD", "ABC")]
    [InlineData(" QU\nJD\t", "ABC")]
    [InlineData("QUI=", "AB")]
    [InlineData("Q U I =\r\n", "AB")]
    [InlineData("&#x51;U<![CDATA[JD]]>", "ABC")]
    [InlineData(" ", "")]
    public void Base64_can_hold_blanks(string text, string expected)
    {
        using var database = MockDocument.Open(
            MockFile.Version4(
                MockFile.Wrap(MockFile.Entry($"<Binary><Key>f</Key><Value>{text}</Value></Binary>"))
            )
        );

        Assert.Empty(database.ReadOnlyReasons);
        Assert.Equal(expected, database.Root.Group.Entries[0].Attachments[0].Content.Text());
    }

    [Theory]
    [InlineData("<!-- mock -->")]
    [InlineData("<?mock data?>")]
    public void Comments_and_processing_instructions_are_refused(string node)
    {
        foreach (
            var document in (string[])
                [
                    node + MockFile.Wrap(""),
                    MockFile.Wrap("") + node,
                    MockFile.Wrap(node),
                    MockFile.Wrap($"<Name>a{node}b</Name>"),
                    MockFile.Wrap($"<Name>{node}</Name>"),
                    MockFile.Wrap($"<IconID>1{node}</IconID>"),
                    MockFile.Wrap($"<Odd>{node}</Odd>"),
                    MockFile.Wrap(Value($"QU{node}JD")),
                    MockFile.Wrap(
                        MockFile.Entry($"<String><Key>k</Key><Value>a{node}b</Value></String>")
                    ),
                ]
        )
        {
            Assert.Equal(
                DatabaseError.InvalidContent,
                Fixture.Refusal(MockFile.Version4(document).Build())
            );
        }
    }

    /// <summary>The number of an attachment in the wrong place, and marks nothing keeps.</summary>
    [Theory]
    [InlineData("<Value Ref=\"0\" ID=\"5\"/>")]
    [InlineData("<Value Ref=\"0\" Protected=\"True\"/>")]
    public void Attributes_the_model_drops_are_flagged(string value)
    {
        var file = MockFile.Version4(
            MockFile.Wrap(MockFile.Entry($"<Binary><Key>f</Key>{value}</Binary>"))
        );
        file.InnerFields.Add((3, [0, 1]));

        Assert.Equal([ReadOnlyReason.UnknownContent], MockDocument.Reasons(file));
    }

    /// <summary>
    /// What a save would lose or put elsewhere is a reason to read only. The names are of the format, so
    /// programs would take one or the other of two, and some look past a namespace.
    /// </summary>
    [Theory]
    [InlineData("<Name>a</Name><Name>b</Name>")]
    [InlineData("<Name a=\"1\">a</Name>")]
    [InlineData("<Times a=\"1\"/>")]
    [InlineData("<Times/><Times/>")]
    [InlineData("text")]
    [InlineData("<DeletedObjects/>")]
    [InlineData("<Entry xmlns=\"mock\"><UUID>AgAAAAAAAAAAAAAAAAAAAA==</UUID></Entry>")]
    [InlineData("<m:Name xmlns:m=\"mock\">a</m:Name>")]
    // The number of an attachment, which a save counts anew, wherever a program put it.
    [InlineData("<Mock Ref=\"0\"/>")]
    [InlineData("<Mock><Inner><Mock m:Ref=\"0\" xmlns:m=\"mock\"/></Inner></Mock>")]
    public void Content_a_save_would_change_is_flagged(string inGroup) =>
        Assert.Equal(
            [ReadOnlyReason.UnknownContent],
            MockDocument.Reasons(MockFile.Version4(MockFile.Wrap(inGroup)))
        );

    /// <summary>A name that only looks like one of the format is unknown and stays.</summary>
    [Theory]
    [InlineData("<name/>")]
    [InlineData("<Entry.Mock/>")]
    [InlineData("<m:Mock xmlns:m=\"mock\" m:a=\"1\"><m:Inner/></m:Mock>")]
    [InlineData("<Mock><Entry/><Name>a</Name></Mock>")]
    [InlineData("<Mock ref=\"0\" Reference=\"0\"/>")]
    public void Unknown_content_is_not_flagged(string inGroup) =>
        Assert.Empty(MockDocument.Reasons(MockFile.Version4(MockFile.Wrap(inGroup))));

    /// <summary>
    /// Only the attachments of entries are written, and get new numbers. The reference would name
    /// another content or none.
    /// </summary>
    [Fact]
    public void An_attachment_of_unknown_content_makes_the_database_read_only()
    {
        const string Of = "<Binary><Key>f</Key><Value Ref=\"{0}\"/></Binary>";
        var file = MockFile.Version4(
            MockFile.Wrap(
                MockFile.Entry(
                    Of.Replace("{0}", "1", StringComparison.Ordinal)
                        + $"<Mock>{Of.Replace("{0}", "0", StringComparison.Ordinal)}</Mock>"
                )
            )
        );
        file.InnerFields.Add((3, [0, (byte)'a']));
        file.InnerFields.Add((3, [0, (byte)'b']));
        using var database = MockDocument.Open(file);

        Assert.Equal([ReadOnlyReason.UnknownContent], database.ReadOnlyReasons);
        using var key = Saved.Key();
        Assert.Equal(
            new WriteResult.Refused(WriteError.ReadOnly),
            Saved.Write(database, key).Result
        );
    }

    /// <summary>
    /// The list of the attachments and two fields of the header have another meaning or none in KDBX 4.
    /// </summary>
    [Fact]
    public void Content_a_conversion_would_change_is_flagged()
    {
        const string Hash = "<HeaderHash>{hash}</HeaderHash>";
        var document = MockFile.Wrap("<Mock/>", Hash + "<Mock/>");
        Assert.Empty(MockDocument.Reasons(MockFile.Version3(document).Plus(77, [1])));
        Assert.Equal(
            [ReadOnlyReason.UnknownContent],
            MockDocument.Reasons(
                MockFile.Version3(MockFile.Wrap("", Hash + "<Binaries><Mock/></Binaries>"))
            )
        );
        foreach (var id in (byte[])[11, 12])
        {
            Assert.Equal(
                [ReadOnlyReason.UnknownHeaderItem],
                MockDocument.Reasons(MockFile.Version3().Plus(id, [1]))
            );
        }
    }

    [Theory]
    [InlineData("us-ascii")]
    [InlineData("iso-8859-1")]
    [InlineData("utf-16")]
    [InlineData("windows-1252")]
    [InlineData("mock")]
    public void A_document_that_declares_another_encoding_is_refused(string encoding) =>
        Assert.Equal(DatabaseError.InvalidContent, Refusal(Encoded(encoding, Encoding.UTF8)));

    [Fact]
    public void A_document_in_another_encoding_is_refused()
    {
        foreach (
            var encoding in (Encoding[])
                [
                    Encoding.Latin1,
                    Encoding.Unicode,
                    Encoding.BigEndianUnicode,
                    Encoding.UTF32,
                    new UnicodeEncoding(false, true),
                    new UnicodeEncoding(true, true),
                ]
        )
        {
            Assert.Equal(DatabaseError.InvalidContent, Refusal(Encoded(null, encoding)));
            Assert.Equal(DatabaseError.InvalidContent, Refusal(Encoded("utf-8", encoding)));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("utf-8")]
    [InlineData("UTF-8")]
    public void A_document_in_utf_8_is_read(string? declared)
    {
        foreach (var hasMark in (bool[])[false, true])
        {
            using var database = MockDocument.Open(Encoded(declared, new UTF8Encoding(hasMark)));
            Assert.Empty(database.ReadOnlyReasons);
            Assert.Equal("p\u00e9", database.Root.Group.Name);
        }
    }

    /// <summary>.NET drops what follows the compressed data, and expands a second part.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void Data_behind_the_compressed_document_is_refused(int major)
    {
        foreach (
            var change in (Func<byte[], byte[]>[])
                [
                    content => [.. content, 0],
                    content => [.. content, .. "junkjunk"u8],
                    // The checksum and the length again: the end alone does not show it.
                    content => [.. content, .. content[^8..]],
                    content => [.. content, .. new byte[20_000]],
                    content => [.. content, .. MockFile.Compress([1])],
                    content => [.. content[..^8], 0, .. content[^8..]],
                    content => [.. content[..^1], (byte)(content[^1] ^ 1)],
                    content => [.. content[..^8], (byte)(content[^8] ^ 1), .. content[^7..]],
                    // A name in the header, which has no place in the model.
                    content => [.. content[..3], 8, .. content[4..10], 65, 0, .. content[10..]],
                    content => content[..5],
                    _ => [],
                ]
        )
        {
            Assert.Equal(DatabaseError.InvalidContent, Refusal(Compressed(major, change)));
        }
        Assert.Empty(MockDocument.Reasons(Compressed(major, content => content)));
    }

    /// <summary>The end of the data at each place of the parts it is read in.</summary>
    [Fact]
    public void Compressed_data_of_any_length_is_read()
    {
        var budget = new Budget(new KdbxLimits(), TestContext.Current.CancellationToken);
        var random = new SeededRandom(TestSettings.FuzzSeed);
        foreach (
            var length in Enumerable
                .Range(1, 40)
                .Concat(Enumerable.Range(16_340, 60))
                .Concat(Enumerable.Range(32_730, 60))
        )
        {
            var bytes = random.Bytes(length);
            using var source = new MemoryStream(MockFile.Compress(bytes));
            using var buffers = new GzipBuffers();
            using var stream = new GzipContentStream(source, budget, buffers);
            using var target = new MemoryStream();
            stream.CopyTo(target);
            Assert.Equal(bytes, target.ToArray());
        }
    }

    /// <summary>The check value every description of the checksum gives.</summary>
    [Fact]
    public void The_checksum_matches_the_published_value() =>
        Assert.Equal(0xCBF43926, ~Crc32.Add(Crc32.Start, "123456789"u8));

    [Fact]
    public void A_last_inner_field_with_content_is_refused()
    {
        var file = new MockFile
        {
            Document = MockFile.Wrap(""),
            ChangeContent = content =>
            {
                var document = content.AsSpan().IndexOf("<KeePassFile"u8);
                return
                [
                    .. content[..(document - 5)],
                    .. (byte[])[MockFile.End, 3, 0, 0, 0, 1, 2, 3],
                    .. content[document..],
                ];
            },
        }.WithFields4();

        Assert.Equal(DatabaseError.InvalidContent, Refusal(file));
    }

    /// <summary>The cancel comes behind the last block, where only the rest is read.</summary>
    [Fact]
    public void A_cancel_ends_the_reading_behind_the_document()
    {
        var file = new MockFile
        {
            Major = 3,
            Minor = 1,
            Document = MockFile.Wrap("", "<HeaderHash>{hash}</HeaderHash>"),
            ChangeBlocks = blocks => blocks.Add(new byte[1 << 20]),
        }
            .WithFields3()
            .Build();

        Assert.InRange(CanceledAt(file, file.Length / 2), file.Length / 2, file.Length - 100_000);
    }

    /// <summary>
    /// Half a million empty blocks: the expansion reads them all before it returns anything.
    /// </summary>
    [Fact]
    public void A_cancel_ends_a_long_expansion_without_output()
    {
        byte[] empty = [0, 0, 0, 0xFF, 0xFF];
        var file = new MockFile
        {
            IsCompressed = true,
            BlockSize = 1 << 14,
            ChangeContent = content =>
                [
                    .. content[..10],
                    .. Enumerable.Repeat(empty, 500_000).SelectMany(block => block),
                    .. content[10..],
                ],
        }
            .WithFields4()
            .Build();
        using var database = MockDocument.Open(file);
        Assert.Empty(database.ReadOnlyReasons);

        Assert.InRange(CanceledAt(file, file.Length / 2), file.Length / 2, file.Length - 100_000);
    }

    [Fact]
    public void The_decryption_is_disposed_with_its_stream()
    {
        using var transform = new Transform();
        using (new AesStream(Stream.Null, transform)) { }

        Assert.True(transform.IsDisposed);
    }

    private static long CanceledAt(byte[] file, long place)
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        using var cancel = new CancellationTokenSource();
        using var stream = new CancelStream(file, place, cancel);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            Engine.Reader().Open(stream, credentials, KeyDerivationLimits.Default, cancel.Token)
        );
        return stream.Position;
    }

    /// <summary>An entry with a protected value of this Base64.</summary>
    private static string Value(string text) =>
        MockFile.Entry($"<String><Key>k</Key><Value Protected=\"True\">{text}</Value></String>");

    private static MockFile Encoded(string? declared, Encoding encoding)
    {
        var document =
            (declared is null ? "" : $"<?xml version=\"1.0\" encoding=\"{declared}\"?>")
            + MockFile.Wrap("<Name>p\u00e9</Name>");
        return new MockFile
        {
            RawDocument = [.. encoding.GetPreamble(), .. encoding.GetBytes(document)],
        }.WithFields4();
    }

    private static MockFile Compressed(int major, Func<byte[], byte[]> change)
    {
        var document = MockFile.Wrap("", major == 3 ? "<HeaderHash>{hash}</HeaderHash>" : "");
        return major == 3
            ? new MockFile
            {
                Major = 3,
                Minor = 1,
                Document = document,
                IsCompressed = true,
                ChangeContent = change,
            }.WithFields3()
            : new MockFile
            {
                Document = document,
                IsCompressed = true,
                ChangeContent = change,
            }.WithFields4();
    }

    private static DatabaseError Refusal(string inGroup, string inMeta = "") =>
        Refusal(MockFile.Version4(MockFile.Wrap(inGroup, inMeta)));

    private static DatabaseError Refusal(MockFile file) => Fixture.Refusal(file.Build());

    private sealed class Transform : ICryptoTransform
    {
        internal bool IsDisposed { get; private set; }

        public bool CanReuseTransform => false;

        public bool CanTransformMultipleBlocks => true;

        public int InputBlockSize => 16;

        public int OutputBlockSize => 16;

        public void Dispose() => IsDisposed = true;

        public int TransformBlock(
            byte[] inputBuffer,
            int inputOffset,
            int inputCount,
            byte[] outputBuffer,
            int outputOffset
        ) => 0;

        public byte[] TransformFinalBlock(byte[] inputBuffer, int inputOffset, int inputCount) =>
            [];
    }
}
