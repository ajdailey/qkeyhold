using System.Globalization;
using System.Xml;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Everything an open database holds counts against one limit.</summary>
public sealed class RetainedMemoryTests
{
    private const long Limit = 1 << 20;

    /// <summary>
    /// Parts that take many times their size in memory, or that no limit of objects counts. Each file is
    /// far below every other limit.
    /// </summary>
    [Theory]
    [InlineData("<X/>")]
    [InlineData("<X>a<![CDATA[b]]><Y/></X>")]
    [InlineData("<X a=\"\" b=\"\" c=\"\" d=\"\" e=\"\"/>")]
    [InlineData("<IconID>x</IconID>")]
    [InlineData("<Times/>")]
    [InlineData("<Group/>")]
    [InlineData("<Entry/>")]
    [InlineData("<Entry><String/></Entry>")]
    [InlineData("<Entry><Binary/></Entry>")]
    [InlineData("<Entry><AutoType><Association/><Association/></AutoType></Entry>")]
    [InlineData("<Entry><CustomData><Item/></CustomData></Entry>")]
    [InlineData("<Entry><String><Value/></String></Entry>")]
    [InlineData("<Entry><String><Key>mock name</Key></String></Entry>")]
    [InlineData("<Entry><String b=\"mock\"/></Entry>")]
    public void Every_part_of_a_document_counts(string part)
    {
        var document = MockFile.Wrap(string.Concat(Enumerable.Repeat(part, 12_000)));

        Assert.Equal(DatabaseError.TooLarge, Refusal(MockFile.Version4(document)));
    }

    /// <summary>The place of a part does not matter: one list of 40,000 in one entry.</summary>
    [Theory]
    [InlineData("<String/>")]
    [InlineData("<Binary/>")]
    [InlineData("<X/>")]
    public void The_parts_of_one_entry_count(string part) =>
        Assert.Equal(
            DatabaseError.TooLarge,
            Refusal(
                MockFile.Version4(
                    MockFile.Wrap(MockFile.Entry(string.Concat(Enumerable.Repeat(part, 40_000))))
                )
            )
        );

    /// <summary>
    /// The parser keeps a name with a prefix, its two parts and the address of a namespace until the
    /// document ends, so a file can fill its table with names that differ.
    /// </summary>
    [Theory]
    [InlineData("<p:e{0}/>", 1000)]
    [InlineData("<e{0}/>", 650)]
    [InlineData("<e p:a{0}=\"\"/>", 1200)]
    [InlineData("<e a{0}=\"\"/>", 800)]
    [InlineData("<e xmlns:n{0}=\"{0}\"/>", 1500)]
    public void Names_count_with_the_table_of_the_parser(string part, int least)
    {
        const int Count = 1000;
        // A letter in front, and long enough that the texts weigh more than the objects.
        var parts = string.Concat(
            Enumerable
                .Range(0, Count)
                .Select(i =>
                    part.Replace(
                        "{0}",
                        i.ToString("D6", CultureInfo.InvariantCulture) + new string('n', 94),
                        StringComparison.Ordinal
                    )
                )
        );
        var file = MockFile.Version4(MockFile.Wrap($"<x xmlns:p=\"u\">{parts}</x>")).Build();
        using var credentials = Fixture.Credentials(Fixture.Password);

        Assert.Equal(
            new OpenResult.Refused(DatabaseError.TooLarge),
            Fixture.Open(
                file,
                credentials,
                new KdbxReader(new KdbxLimits { RetainedBytes = least * Count })
            )
        );
    }

    [Fact]
    public void Values_texts_and_inner_fields_count()
    {
        var text = new string('a', 1_100_000);
        Assert.Equal(
            DatabaseError.TooLarge,
            Refusal(Entry($"<String><Value>{text}</Value></String>"))
        );
        Assert.Equal(DatabaseError.TooLarge, Refusal(Entry($"<Tags>{text[..600_000]}</Tags>")));
        Assert.Equal(DatabaseError.TooLarge, Refusal(Entry($"<X>{text}</X>")));
        Assert.Equal(DatabaseError.TooLarge, Refusal(Entry($"<X a=\"{text[..600_000]}\"/>")));
        foreach (var id in (byte[])[3, 77])
        {
            var file = MockFile.Version4();
            file.InnerFields.AddRange(Enumerable.Repeat((id, (byte[])[0]), 12_000));
            Assert.Equal(DatabaseError.TooLarge, Refusal(file));
        }
    }

    /// <summary>A normal entry costs less than this in the count, so the limit leaves it room.</summary>
    [Fact]
    public void Ordinary_entries_stay_far_below_the_limit()
    {
        var fields = string.Concat(
            ((string[])["Title", "UserName", "Password", "URL", "Notes"]).Select(name =>
                $"<String><Key>{name}</Key><Value>mock value</Value></String>"
            )
        );
        var entry = MockFile.Entry(
            "<Times><CreationTime>2024-02-29T12:34:56Z</CreationTime></Times><AutoType/>" + fields
        );
        var file = MockFile.Version4(MockFile.Wrap(string.Concat(Enumerable.Repeat(entry, 1000))));
        using var credentials = Fixture.Credentials(Fixture.Password);

        var opened = Assert.IsType<OpenResult.Opened>(
            Fixture.Open(
                file.Build(),
                credentials,
                new KdbxReader(new KdbxLimits { RetainedBytes = 1700 * 1000 })
            )
        );
        opened.Database.Dispose();
    }

    /// <summary>
    /// The default limits, divided by 400, hold 1,000 versions of an entry as KeePass writes them. So
    /// 100,000 entries with 3 older versions each fit.
    /// </summary>
    [Fact]
    public void The_default_limits_fit_a_large_database()
    {
        const int Part = 400;
        const string Time = "AAAAAAAAAAA=";
        var fields = string.Concat(
            ((string[])["Notes", "Password", "Title", "URL", "UserName"]).Select(name => $"""

                                <String>
                                    <Key>{name}</Key>
                                    <Value>{new string('a', 30)}</Value>
                                </String>
                """
            )
        );
        var entry = MockFile
            .Entry(
                $"""

                                <IconID>0</IconID>
                                <ForegroundColor />
                                <BackgroundColor />
                                <OverrideURL />
                                <Tags />
                                <Times>
                                    <LastModificationTime>{Time}</LastModificationTime>
                                    <CreationTime>{Time}</CreationTime>
                                    <LastAccessTime>{Time}</LastAccessTime>
                                    <ExpiryTime>{Time}</ExpiryTime>
                                    <Expires>False</Expires>
                                    <UsageCount>0</UsageCount>
                                    <LocationChanged>{Time}</LocationChanged>
                                </Times>{fields}
                                <AutoType>
                                    <Enabled>True</Enabled>
                                    <DataTransferObfuscation>0</DataTransferObfuscation>
                                </AutoType>
                """
            )
            // KeePass indents with one tab for each level.
            .Replace("    ", "\t", StringComparison.Ordinal);
        var limits = new KdbxLimits();
        using var credentials = Fixture.Credentials(Fixture.Password);

        var opened = Assert.IsType<OpenResult.Opened>(
            Fixture.Open(
                MockFile
                    .Version4(MockFile.Wrap(string.Concat(Enumerable.Repeat(entry, 1000))))
                    .Build(),
                credentials,
                new KdbxReader(
                    limits with
                    {
                        ExpandedBytes = limits.ExpandedBytes / Part,
                        RetainedBytes = limits.RetainedBytes / Part,
                        Elements = limits.Elements / Part,
                        Objects = limits.Objects / Part,
                    }
                )
            )
        );
        Assert.Empty(opened.Database.ReadOnlyReasons);
        opened.Database.Dispose();
    }

    [Fact]
    public void Texts_side_by_side_are_one_part()
    {
        using var database = MockDocument.Open(
            MockFile.Version4(MockFile.Wrap("<X>a<![CDATA[b]]>&#99; <![CDATA[]]><Y/>d</X>"))
        );

        var content = Assert.Single(database.Root.Group.UnknownElements).Content;
        Assert.Equal(
            ["abc ", "Y", "d"],
            content.Select(part => part.Element?.Name ?? part.Text.Text())
        );
    }

    /// <summary>A count below the real size would let a file take more than the limit says.</summary>
    [Fact]
    public void The_count_is_not_less_than_what_the_runtime_takes()
    {
        Check(() => new KdbxEntry { FieldList = { new KdbxField() }, AttachmentList = { new() } });
        Check(() => new KdbxGroup { EntryList = { null! }, GroupList = { null! } });
        Check(() => new KdbxTimes());
        Check(() => new KdbxField());
        Check(() => new KdbxAttachment());
        Check(() => new KdbxAutoType { WindowList = { null! } });
        Check(() => new KdbxAutoTypeWindow());
        Check(() => new KdbxCustomData());
        Check(() => new KdbxIcon());
        Check(() => new KdbxDeletedObject());
        Check(() => new KdbxMeta());
        Check(() => new KdbxMemoryProtection());
        Check(() => new KdbxList<KdbxEntry> { ItemList = { null! } });
        var text = new string('a', 1000);
        Assert.InRange(Allocated(() => new string('b', 1001)), 1, ModelSize.Of(text) + 8);
        Assert.InRange(
            Allocated(() => new SecretValue(null!, default, false)),
            1,
            ModelSize.Value - 16
        );
        Assert.InRange(
            Allocated(() =>
            {
                var parent = new KdbxTimes();
                parent.AddUnknown(
                    new UnknownElement(
                        0,
                        "",
                        new List<AttributeText> { null! },
                        new List<UnknownContent> { null! }
                    )
                );
                return parent;
            }) - Allocated(() => new KdbxTimes()),
            1,
            ModelSize.Unknown
        );
        Assert.InRange(
            Allocated(() => new UnknownContent(null, null)),
            1,
            ModelSize.UnknownPart - 16
        );
        Assert.InRange(Allocated(() => new AttributeText("", "")), 1, ModelSize.Attribute - 16);
    }

    /// <summary>The table of the parser with 5,000 names, its doubled array included.</summary>
    [Fact]
    public void The_count_of_a_name_is_not_less_than_its_place_in_the_table()
    {
        const int Count = 5000;
        var locals = Enumerable
            .Range(0, Count)
            .Select(i => i.ToString("D6", CultureInfo.InvariantCulture))
            .ToArray();
        var table = new NameTable();
        var before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var local in locals)
        {
            table.Add(local.ToCharArray(), 0, local.Length);
            var both = $"p:{local}".ToCharArray();
            table.Add(both, 0, both.Length);
        }
        var taken = GC.GetAllocatedBytesForCurrentThread() - before;

        // The arrays and texts made only to fill the table.
        var others = Count * (3 * (32 + (2L * 8)));
        Assert.InRange(taken - others, 1, Count * ModelSize.OfName("p:000000"));
    }

    /// <summary>Compares a node; 16 bytes are its place in a list that has doubled.</summary>
    private static void Check(Func<KdbxNode> create)
    {
        var node = create();
        Assert.InRange(Allocated(create), 1, ModelSize.Of(node) - 16 + Inner(node));
    }

    /// <summary>The nodes a sample holds, which count on their own.</summary>
    private static long Inner(KdbxNode node) =>
        node is KdbxEntry
            ? Allocated(() => new KdbxField()) + Allocated(() => new KdbxAttachment())
            : 0;

    /// <summary>The least of some tries, because the first one compiles the code.</summary>
    private static long Allocated(Func<object> create)
    {
        var least = long.MaxValue;
        for (var i = 0; i < 20; i++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            var created = create();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            GC.KeepAlive(created);
        }
        return least;
    }

    private static MockFile Entry(string children) =>
        MockFile.Version4(MockFile.Wrap(MockFile.Entry(children)));

    private static DatabaseError Refusal(MockFile file)
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        return Assert
            .IsType<OpenResult.Refused>(
                Fixture.Open(
                    file.Build(),
                    credentials,
                    new KdbxReader(new KdbxLimits { RetainedBytes = Limit })
                )
            )
            .Error;
    }
}
