using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

public sealed class HeaderTests
{
    [Fact]
    public void The_mock_files_open()
    {
        Assert.Empty(MockDocument.Reasons(MockFile.Version4()));
        Assert.Empty(MockDocument.Reasons(MockFile.Version4(isCompressed: true)));
        Assert.Empty(MockDocument.Reasons(MockFile.Version3()));
        Assert.Empty(MockDocument.Reasons(MockFile.Version3(isCompressed: true)));
    }

    [Theory]
    [InlineData("", DatabaseError.NotADatabase)]
    [InlineData("03", DatabaseError.NotADatabase)]
    [InlineData("504B030414000000", DatabaseError.NotADatabase)]
    [InlineData("03D9A29A00000000", DatabaseError.NotADatabase)]
    [InlineData("03D9A29A65FB4BB503000000", DatabaseError.OlderFormat)]
    [InlineData("03D9A29A66FB4BB500000200", DatabaseError.OlderFormat)]
    [InlineData("03D9A29A67FB4BB5", DatabaseError.Truncated)]
    [InlineData("03D9A29A67FB4BB500000200", DatabaseError.UnsupportedVersion)]
    [InlineData("03D9A29A67FB4BB500000300", DatabaseError.UnsupportedVersion)]
    [InlineData("03D9A29A67FB4BB502000300", DatabaseError.UnsupportedVersion)]
    [InlineData("03D9A29A67FB4BB500000500", DatabaseError.UnsupportedVersion)]
    [InlineData("03D9A29A67FB4BB50000FFFF", DatabaseError.UnsupportedVersion)]
    [InlineData("03D9A29A67FB4BB500000400", DatabaseError.Truncated)]
    public void Other_files_and_versions_have_an_error_each(string start, DatabaseError error)
    {
        var file = Convert.FromHexString(start);

        Assert.Equal(error, Fixture.Refusal(file));
        Assert.Equal(
            new InspectResult.Refused(error),
            new KdbxReader().Inspect(new MemoryStream(file), TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public void A_newer_minor_version_opens_for_reading() =>
        Assert.Equal(
            [ReadOnlyReason.NewerVersion],
            MockDocument.Reasons(new MockFile { Minor = 2 }.WithFields4())
        );

    [Fact]
    public void Unknown_fields_are_kept_in_their_order()
    {
        using var database = MockDocument.Open(
            MockFile.Version4().Plus(200, [1]).Plus(1, "x"u8.ToArray()).Plus(200, [])
        );

        Assert.Empty(database.ReadOnlyReasons);
        Assert.Equal(
            [(200, ""), (1, "78"), (200, "01")],
            database.FileHeader.UnknownFields.Select(field =>
                ((int)field.Id, Convert.ToHexString(field.Value.Span))
            )
        );
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(11)]
    public void A_field_of_version_4_is_needed_once_and_in_its_length(byte id)
    {
        Assert.Equal(
            DatabaseError.InvalidContent,
            Fixture.Refusal(MockFile.Version4().Without(id).Build())
        );
        Assert.Equal(
            DatabaseError.DamagedHeader,
            Fixture.Refusal(MockFile.Version4().Plus(id, [1]).Build())
        );
        Assert.Equal(
            DatabaseError.InvalidContent,
            Fixture.Refusal(MockFile.Version4().With(id, [1]).Build())
        );
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(10)]
    public void A_field_of_version_3_is_needed_once_and_in_its_length(byte id)
    {
        Assert.Equal(
            DatabaseError.DamagedHeader,
            Fixture.Refusal(MockFile.Version3().Without(id).Build())
        );
        Assert.Equal(
            DatabaseError.DamagedHeader,
            Fixture.Refusal(MockFile.Version3().Plus(id, [1]).Build())
        );
        Assert.Equal(
            DatabaseError.DamagedHeader,
            Fixture.Refusal(MockFile.Version3().With(id, [1]).Build())
        );
    }

    [Fact]
    public void Unknown_algorithms_have_an_error_each()
    {
        // The UUID in use for Twofish by a plugin.
        var twofish = Convert.FromHexString("AD68F29F576F4BB9A36AD47AF965346C");
        Assert.Equal(
            DatabaseError.UnsupportedCipher,
            Fixture.Refusal(MockFile.Version4().With(2, twofish).Build())
        );
        Assert.Equal(
            DatabaseError.UnsupportedCompression,
            Fixture.Refusal(MockFile.Version4().With(3, MockFile.Int32(2)).Build())
        );
        Assert.Equal(
            DatabaseError.UnsupportedKeyDerivation,
            Fixture.Refusal(
                MockFile.Version4().With(11, MockFile.Dictionary((0x42, "$UUID", twofish))).Build()
            )
        );
        Assert.Equal(
            DatabaseError.UnsupportedInnerCipher,
            Fixture.Refusal(MockFile.Version3().With(10, MockFile.Int32(1)).Build())
        );
    }

    [Theory]
    [InlineData(-1, DatabaseError.DamagedHeader)]
    [InlineData(int.MinValue, DatabaseError.DamagedHeader)]
    [InlineData(int.MaxValue, DatabaseError.TooLarge)]
    [InlineData((16 << 20) - 5, DatabaseError.Truncated)]
    public void A_wrong_length_costs_no_memory(int length, DatabaseError error)
    {
        byte[] file =
        [
            .. Convert.FromHexString("03D9A29A67FB4BB50000040004"),
            .. BitConverter.GetBytes(length),
            1,
        ];
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(error, Fixture.Refusal(file));

        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
    }

    [Fact]
    public void Many_empty_fields_end_at_the_limit()
    {
        var file = new MockFile();
        file.Fields.AddRange(Enumerable.Repeat(((byte)200, Array.Empty<byte>()), 1000));
        var reader = new KdbxReader(new KdbxLimits { HeaderBytes = 2000 });
        using var credentials = Fixture.Credentials(Fixture.Password);

        Assert.Equal(
            new OpenResult.Refused(DatabaseError.TooLarge),
            Fixture.Open(file.Build(), credentials, reader)
        );
    }

    /// <summary>Each field cost 4 KiB of pinned memory before the key was checked.</summary>
    [Fact]
    public void Small_fields_cost_little_and_have_a_most_number()
    {
        var file = new MockFile();
        // The five known fields and the last one count too.
        file.Fields.AddRange(Enumerable.Repeat(((byte)200, (byte[])[1]), 1018));
        var most = file.WithFields4().Build();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.IsType<InspectResult.Header>(Inspect(most));
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);

        Assert.Equal(
            new InspectResult.Refused(DatabaseError.TooLarge),
            Inspect(file.Plus(200, []).Build())
        );
    }

    [Fact]
    public void A_cancel_ends_the_reading_of_the_header()
    {
        var file = MockFile.Version4().Plus(200, new byte[1 << 20]).Build();
        using var cancel = new CancellationTokenSource();
        using var stream = new CancelStream(file, 1000, cancel);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new KdbxReader().Inspect(stream, cancel.Token)
        );
        Assert.InRange(stream.Position, 1000, 200_000);
    }

    /// <summary>
    /// The fields of KDBX 3.1 alone. In a file of KDBX 4 other programs refuse it or miss its key.
    /// </summary>
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void A_field_of_another_version_is_flagged(byte id) =>
        Assert.Equal(
            [ReadOnlyReason.UnknownHeaderItem],
            MockDocument.Reasons(MockFile.Version4().Plus(id, [1]))
        );

    /// <summary>What the last field holds is not kept, so other data there would be lost.</summary>
    [Theory]
    [InlineData("", null)]
    [InlineData("0D0A0D0A", null)]
    [InlineData("00D0AD0A", null)]
    [InlineData("00D0AD0B", ReadOnlyReason.UnknownHeaderItem)]
    [InlineData("0D0A0D0B", ReadOnlyReason.UnknownHeaderItem)]
    [InlineData("0D0A0D0A00", ReadOnlyReason.UnknownHeaderItem)]
    public void The_last_field_holds_a_known_mark_or_is_flagged(
        string bytes,
        ReadOnlyReason? reason
    ) =>
        Assert.Equal(
            reason is null ? [] : [reason.Value],
            MockDocument.Reasons(
                MockFile.Version4().With(MockFile.End, Convert.FromHexString(bytes))
            )
        );

    private static InspectResult Inspect(byte[] file) =>
        new KdbxReader().Inspect(new MemoryStream(file), TestContext.Current.CancellationToken);

    /// <summary>Version, items, and the error, or the reason to read only.</summary>
    [Theory]
    [InlineData("", DatabaseError.InvalidContent)]
    [InlineData("00", DatabaseError.InvalidContent)]
    [InlineData("0001", DatabaseError.InvalidContent)]
    [InlineData("0002 00", DatabaseError.UnsupportedVersion)]
    [InlineData("0000 00", DatabaseError.UnsupportedVersion)]
    [InlineData("0001 04 FFFFFFFF", DatabaseError.InvalidContent)]
    [InlineData("0001 04 FFFFFF7F", DatabaseError.InvalidContent)]
    [InlineData("0001 04 01000000 61 FFFFFFFF", DatabaseError.InvalidContent)]
    [InlineData("0001 04 01000000 61 03000000 000000 00", DatabaseError.InvalidContent)]
    [InlineData("0001 08 01000000 61 00000000 00", DatabaseError.InvalidContent)]
    [InlineData("0001 18 01000000 FF 00000000 00", DatabaseError.InvalidContent)]
    [InlineData(
        "0001 18 01000000 61 00000000 18 01000000 61 00000000 00",
        DatabaseError.InvalidContent
    )]
    [InlineData("0001 00", null)]
    [InlineData("0101 00", ReadOnlyReason.UnknownHeaderItem)]
    [InlineData("0001 00 01", ReadOnlyReason.UnknownHeaderItem)]
    [InlineData("0001 99 01000000 61 02000000 0102 00", null)]
    public void A_dictionary_is_read_or_refused(string bytes, object? expected)
    {
        var file = MockFile
            .Version4()
            .Plus(12, Convert.FromHexString(bytes.Replace(" ", "", StringComparison.Ordinal)));
        if (expected is DatabaseError error)
        {
            Assert.Equal(error, Fixture.Refusal(file.Build()));
        }
        else
        {
            Assert.Equal(
                expected is ReadOnlyReason reason ? [reason] : [],
                MockDocument.Reasons(file)
            );
        }
    }

    [Fact]
    public void A_dictionary_has_a_most_number_of_items()
    {
        var file = MockFile
            .Version4()
            .Plus(
                12,
                MockFile.Dictionary([
                    .. Enumerable.Range(0, 4097).Select(i => ((byte)0x42, $"{i}", (byte[])[])),
                ])
            );

        Assert.Equal(DatabaseError.TooLarge, Fixture.Refusal(file.Build()));
    }

    [Fact]
    public void A_text_of_the_header_is_kept_as_it_is()
    {
        var name = "a\u202e\u200b\ufe0f";
        using var database = MockDocument.Open(
            MockFile
                .Version4()
                .Plus(12, MockFile.Dictionary((0x18, name, Encoding.UTF8.GetBytes(name))))
        );

        var item = Assert.Single(database.FileHeader.PublicCustomData!.Items);
        Assert.Equal((name, name), (item.Name, Encoding.UTF8.GetString(item.Value.Span)));
    }
}
