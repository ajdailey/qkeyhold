using System.Buffers.Binary;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What is written can be read again and is what was there.</summary>
public sealed class WriterTests
{
    /// <summary>The databases of the clients, with the password and the key file of each.</summary>
    public static TheoryData<string, string?, string?> Fixtures { get; } =
    [
        .. FixtureTests.Matrix.Select(row => new TheoryDataRow<string, string?, string?>(
            $"{row.Data.Item1}-{row.Data.Item2}-{row.Data.Item3}.kdbx",
            row.Data.Item3 == "keyfile" ? null : Fixture.Password,
            row.Data.Item3 == "password" ? null : Fixture.KeyFile
        )),
        .. FixtureTests.Uncompressed.Select(row => new TheoryDataRow<string, string?, string?>(
            $"keepass-{row.Data}-plain.kdbx",
            Fixture.Password,
            null
        )),
        .. FixtureTests.Special.Select(row => new TheoryDataRow<string, string?, string?>(
            row.Data.Item1,
            row.Data.Item2,
            row.Data.Item3
        )),
        new TheoryDataRow<string, string?, string?>("keepassxc-new.kdbx", Fixture.Password, null),
    ];

    /// <summary>The key of the file opens the new one: salt and cost stay.</summary>
    [Theory]
    [MemberData(nameof(Fixtures))]
    public void A_database_of_a_client_stays_the_same(
        string name,
        string? password,
        string? keyFile
    )
    {
        using var credentials = Fixture.Credentials(password, keyFile);
        var opened = Assert.IsType<OpenResult.Opened>(
            Fixture.Open(Fixture.Read(name), credentials)
        );
        using var key = opened.Key;
        using var database = Assert.IsType<KdbxDatabase>(opened.Database);

        var (result, file) = Saved.Write(database, key, converts: database.Header.Major == 3);
        using var again = Fixture.Opened(Fixture.Open(file, credentials));

        Assert.Empty(again.ReadOnlyReasons);
        Assert.Empty(ModelComparison.Differences(database, again));
        Assert.Equal(database.Contents, again.Contents);
        Assert.Equal(again.Header, Assert.IsType<WriteResult.Written>(result).Header);
        Assert.Equal(
            database.Header.Major == 3
                ? database.Header with
                {
                    Major = 4,
                    Minor = 0,
                }
                : database.Header,
            again.Header
        );
        Assert.Equal("QKeyhold", again.Meta.Generator);
    }

    [Theory]
    [InlineData("")]
    [InlineData(
        "<Mock a=\"1&quot;&#xA;&lt;\" p:b=\"\" xmlns:p=\"u\">x &amp; <Inner/>y<p:Two/></Mock>"
    )]
    [InlineData("<Mock Protected=\"True\">{p:unknown}</Mock><Mock/>")]
    public void Everything_the_model_has_is_written(string unknown)
    {
        var file = FullDocument.File(unknown);
        if (unknown.Length > 0)
        {
            file.Plus(77, [1, 2]).InnerFields.Add((88, [3, 4]));
        }
        using var database = MockDocument.Open(file);

        using var again = Saved.Reopened(database, new KdbxWriter());

        Assert.Empty(ModelComparison.Differences(database, again));
        Assert.Empty(again.ReadOnlyReasons);
    }

    /// <summary>The clients read each text back; <c>docs/fixtures.md</c> has the check.</summary>
    [Fact]
    public void Texts_keep_every_character()
    {
        var text = string.Concat(
            Enumerable
                .Range(9, 0xD800 - 9)
                .Concat(Enumerable.Range(0xE000, 0xFFFE - 0xE000))
                .Concat([0x10000, 0x1F600, 0x10FFFF])
                .Where(each => each is >= 0x20 or 9 or 10 or 13)
                .Select(char.ConvertFromUtf32)
        );
        using var database = Mock.New();
        var editor = Mock.Editor(database);
        editor.AddGroup(database.Root.Group, text);
        var entry = Mock.Entry(editor, database.Root.Group, ("Title", text, false));
        Mock.Set(editor, entry, "Hidden", text + "\0\u0001\ufffe\uffff", true);

        using var again = Saved.Reopened(database);

        Assert.Empty(ModelComparison.Differences(database, again));
        Assert.Equal(text, again.Root.Group.Groups[0].Name);
        Assert.Equal(text, MockContent.Field(again.Root.Group.Entries[0], "Title").Text());
    }

    /// <summary>Lengths around the parts in which text, Base64, content and blocks are written.</summary>
    [Fact]
    public void Values_of_any_length_are_written()
    {
        using var database = Mock.New();
        var editor = Mock.Editor(database);
        foreach (var size in (int[])[0, 1, 2, 3, 15, 16, 17, 3072, 65_536, 1 << 20, 1_100_000])
        {
            foreach (var length in (int[])[Math.Max(0, size - 1), size, size + 1])
            {
                var text = string.Concat(Bytes(length).Select(each => (char)(32 + (each % 200))));
                var entry = Mock.Entry(
                    editor,
                    database.Root.Group,
                    ("Plain", text, false),
                    ("Hidden", text, true)
                );
                Mock.Attach(editor, entry, "a", Bytes(length));
            }
        }

        foreach (var cipher in Enum.GetValues<DatabaseCipher>())
        {
            foreach (var isCompressed in (bool[])[false, true])
            {
                database.MarkSaved(
                    database.Header with
                    {
                        Cipher = cipher,
                        IsCompressed = isCompressed,
                    }
                );
                using var again = Saved.Reopened(database);
                Assert.Empty(ModelComparison.Differences(database, again));
                Assert.Equal(
                    (cipher, isCompressed),
                    (again.Header.Cipher, again.Header.IsCompressed)
                );
            }
        }
    }

    [Fact]
    public void Two_saves_share_no_random_value()
    {
        using var database = Fixture.Open("keepass-40-aes-argon2d-password.kdbx", Fixture.Password);
        using var credentials = Fixture.Credentials(Fixture.Password);
        var seen = new HashSet<string>();
        const int Saves = 4;
        for (var i = 0; i < Saves; i++)
        {
            using var key = Saved.Key(database.Header.KeyDerivation);
            var file = Saved.Write(database, key).File;
            var fields = Decoded.Header(file);
            Assert.True(seen.Add($"seed {Convert.ToHexString(fields[4])}"));
            Assert.True(seen.Add($"iv {Convert.ToHexString(fields[7])}"));
            Assert.True(seen.Add($"salt {Convert.ToHexString(key.Salt.Span)}"));
            var inner = Decoded.Content(file, key.Key.Span);
            Assert.Equal(
                (2, 64),
                (inner[9], BinaryPrimitives.ReadInt32LittleEndian(inner.AsSpan(10)))
            );
            Assert.True(seen.Add($"inner {Convert.ToHexString(inner.AsSpan(14, 64))}"));
            Assert.Equal((32, 16), (fields[4].Length, fields[7].Length));
        }
        Assert.Equal(4 * Saves, seen.Count);
        // No value is one of zeros, which a buffer cleared too early would give.
        Assert.DoesNotContain(seen, value => value.EndsWith("00000000", StringComparison.Ordinal));
    }

    [Fact]
    public void The_header_ends_as_the_format_says_and_the_document_has_no_hash()
    {
        using var database = Fixture.Open("keepass-31-aes-aeskdf-plain.kdbx", Fixture.Password);
        using var key = Saved.Key();

        var file = Saved.Write(database, key, converts: true).File;

        Assert.Equal("\r\n\r\n"u8.ToArray(), Decoded.Header(file)[0]);
        var document = Encoding.UTF8.GetString(Decoded.Content(file, key.Key.Span));
        Assert.Contains(
            "<KeePassFile><Meta><Generator>QKeyhold</Generator>",
            document,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain("HeaderHash", document, StringComparison.Ordinal);
        Assert.DoesNotContain("<Binaries>", document, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "", null)]
    [InlineData("", "<Tags></Tags>", null)]
    [InlineData("", "<PreviousParentGroup>AgAAAAAAAAAAAAAAAAAAAA==</PreviousParentGroup>", null)]
    [InlineData(
        "",
        "<Entry><UUID>AgAAAAAAAAAAAAAAAAAAAA==</UUID><QualityCheck>True</QualityCheck></Entry>",
        null
    )]
    [InlineData("<CustomIcons><Icon><Name/></Icon></CustomIcons>", "", null)]
    [InlineData("", "<Tags>a</Tags>", NewerContent.GroupTags)]
    [InlineData(
        "",
        "<Entry><UUID>AgAAAAAAAAAAAAAAAAAAAA==</UUID><QualityCheck>False</QualityCheck></Entry>",
        NewerContent.QualityCheck
    )]
    [InlineData(
        "",
        "<Entry><UUID>AgAAAAAAAAAAAAAAAAAAAA==</UUID><History><Entry><UUID>AgAAAAAAAAAAAAAAAAAAAA==</UUID><QualityCheck>False</QualityCheck></Entry></History></Entry>",
        NewerContent.QualityCheck
    )]
    [InlineData(
        "<CustomIcons><Icon><Name>a</Name></Icon></CustomIcons>",
        "",
        NewerContent.IconDetails
    )]
    [InlineData(
        "<CustomIcons><Icon><LastModificationTime>8HBy3Q4AAAA=</LastModificationTime></Icon></CustomIcons>",
        "",
        NewerContent.IconDetails
    )]
    [InlineData(
        "<CustomData><Item><Key>a</Key><LastModificationTime>8HBy3Q4AAAA=</LastModificationTime></Item></CustomData>",
        "",
        NewerContent.CustomDataTimes
    )]
    [InlineData(
        "",
        "<CustomData><Item><Key>a</Key><LastModificationTime>8HBy3Q4AAAA=</LastModificationTime></Item></CustomData>",
        NewerContent.CustomDataTimes
    )]
    public void Only_newer_content_raises_the_version(
        string meta,
        string group,
        NewerContent? expected
    )
    {
        using var database = MockDocument.Open(MockFile.Version4(MockFile.Wrap(group, meta)));
        using var key = Saved.Key();

        var (result, file) = Saved.Write(database, key);

        var written = Assert.IsType<WriteResult.Written>(result);
        Assert.Equal(expected is null ? [] : [expected.Value], written.NewerContent);
        Assert.Equal(expected is null ? 0 : 1, written.Header.Minor);
        Assert.Equal(written.Header.Minor, file[8]);
    }

    [Fact]
    public void An_unused_attachment_is_not_written()
    {
        var file = MockFile.Version4(
            MockFile.Wrap(
                MockFile.Entry(
                    "<Binary><Key>f</Key><Value Ref=\"1\"/></Binary><Binary><Key>g</Key><Value Ref=\"1\"/></Binary>"
                )
            )
        );
        file.InnerFields.Add((3, [0, .. "unused"u8]));
        file.InnerFields.Add((3, [0, .. "used"u8]));
        using var database = MockDocument.Open(file);
        Assert.Equal(2, database.Attachments.Count);

        using var again = Saved.Reopened(database);

        Assert.Equal("used", Assert.Single(again.Attachments).Value.Text());
        Assert.Equal(
            [0, 0],
            again.Root.Group.Entries[0].Attachments.Select(each => each.Reference)
        );
    }

    /// <summary>Bytes that do not repeat with the size of a buffer.</summary>
    private static byte[] Bytes(int length) =>
        [.. Enumerable.Range(0, length).Select(i => (byte)((i * 7) + (i / 251)))];
}
