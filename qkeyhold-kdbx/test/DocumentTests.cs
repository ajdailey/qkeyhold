using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

public sealed class DocumentTests
{
    /// <summary>Characters a client may hide, and which a later save must write back.</summary>
    private const string Strange =
        "  a\u200bb\u202ec\u2764\ufe0f\ufeff\U000e0100\u180b\ue000 \u0085\u2028\t ";

    [Fact]
    public void Every_text_is_kept_unchanged()
    {
        using var database = Read(
            $"<Name>{Strange}</Name><Notes>{Strange}</Notes><Tags>{Strange}</Tags>"
                + $"<CustomData><Item><Key>{Strange}</Key><Value>{Strange}</Value></Item></CustomData>"
                + MockFile.Entry(
                    $"<Tags>{Strange}</Tags><String><Key>{Strange}</Key><Value>{Strange}</Value></String>"
                        + $"<String><Key>x</Key><Value Protected=\"True\">{{p:{Strange}}}</Value></String>"
                        + $"<Binary><Key>{Strange}</Key><Value/></Binary>"
                        + $"<Odd a=\"{Strange.Replace('\t', ' ')}\">{Strange}</Odd>"
                )
        );

        var group = database.Root.Group;
        var entry = group.Entries[0];
        var data = Assert.Single(group.CustomData!.Items);
        var odd = Assert.Single(entry.UnknownElements);
        Assert.All(
            (string?[])
                [
                    group.Name,
                    group.Notes,
                    group.Tags,
                    data.Key,
                    data.Value.Text(),
                    entry.Tags,
                    entry.Fields[0].Key,
                    entry.Fields[0].Value.Text(),
                    entry.Fields[1].Value.Text(),
                    entry.Attachments[0].Name,
                    Assert.Single(odd.Content).Text.Text(),
                ],
            text => Assert.Equal(Strange, text)
        );
        Assert.Equal(Strange.Replace('\t', ' '), Assert.Single(odd.Attributes).Value);
    }

    /// <summary>A part of the text buffer ends between the halves of a character.</summary>
    [Fact]
    public void A_long_text_is_kept_whole()
    {
        var text = "x" + string.Concat(Enumerable.Repeat("\U0001F600", 40_000));
        using var database = Read(
            MockFile.Entry(
                $"<String><Key>a</Key><Value>{text}</Value></String>"
                    + $"<String><Key>b</Key><Value Protected=\"True\">{{p:{text}}}</Value></String>"
                    + $"<String><Key>c</Key><Value>1<![CDATA[<2>]]>&lt;3&#x9;</Value></String>"
            )
        );

        var fields = database.Root.Group.Entries[0].Fields;
        Assert.Equal(text, fields[0].Value.Text());
        Assert.Equal(text, fields[1].Value.Text());
        Assert.Equal("1<2><3\t", fields[2].Value.Text());
    }

    /// <summary>
    /// The key stream runs on through values in unknown elements, in the history and in attachments.
    /// </summary>
    [Fact]
    public void Protected_values_are_decrypted_in_document_order()
    {
        using var database = Read(
            "<Odd Protected=\"True\">{p:one}</Odd>"
                + "<Odd><Inner Protected=\"True\">{p:two}</Inner></Odd>"
                + MockFile.Entry(
                    "<String><Value Protected=\"True\">{p:three}</Value><Key>k</Key></String>"
                        + "<Binary><Key>f</Key><Value Protected=\"True\">{p:four}</Value></Binary>"
                        + "<String><Key>e</Key><Value Protected=\"True\"/></String>"
                        + "<History>"
                        + MockFile.Entry(
                            "<String><Key>k</Key><Value Protected=\"True\">{p:five}</Value></String>"
                        )
                        + "</History>"
                )
        );

        var group = database.Root.Group;
        var entry = group.Entries[0];
        Assert.Equal("one", group.UnknownElements[0].Content[0].Text.Text());
        Assert.True(group.UnknownElements[0].Content[0].Text!.IsProtected);
        Assert.Equal("two", group.UnknownElements[1].Content[0].Element!.Content[0].Text.Text());
        Assert.Equal("three", entry.Fields[0].Value.Text());
        Assert.Equal("four", entry.Attachments[0].Content.Text());
        Assert.Equal("", entry.Fields[1].Value.Text());
        Assert.Equal("five", entry.History!.Items[0].Fields[0].Value.Text());
    }

    [Fact]
    public void Unknown_elements_are_kept_with_their_place()
    {
        using var database = Read(
            "<Name>n</Name>text<New x=\"1\" y=\"2\">a<B/>c<D>d</D></New><Name>second</Name>"
                + "<z:Name xmlns:z=\"mock\">other</z:Name>",
            "<Generator>g</Generator><New/>",
            "<New/>"
        );

        // Of the second name, not of the unknown elements.
        Assert.Equal([ReadOnlyReason.UnknownContent], database.ReadOnlyReasons);
        var group = database.Root.Group;
        Assert.Equal("n", group.Name);
        // The UUID is child 0.
        Assert.Equal(
            [(2, "New"), (3, "Name"), (4, "z:Name")],
            group.UnknownElements.Select(element => (element.Index, element.Name))
        );
        var element = group.UnknownElements[0];
        Assert.Equal(
            [new AttributeText("x", "1"), new AttributeText("y", "2")],
            element.Attributes
        );
        Assert.Equal(
            ["a", "B", "c", "D"],
            element.Content.Select(part => part.Element?.Name ?? part.Text.Text())
        );
        Assert.Equal((1, "New"), Place(database.Meta));
        Assert.Equal((1, "New"), Place(database.Root));
    }

    [Theory]
    [InlineData("<IconID>x</IconID>")]
    [InlineData("<IconID>99999999999</IconID>")]
    [InlineData("<IconID></IconID>")]
    [InlineData("<IsExpanded>1</IsExpanded>")]
    [InlineData("<EnableSearching>maybe</EnableSearching>")]
    [InlineData("<CustomIconUUID>AAAA</CustomIconUUID>")]
    [InlineData("<CustomIconUUID>&#x202e;</CustomIconUUID>")]
    [InlineData("<LastTopVisibleEntry>AQAAAAAAAAAAAAAAAAAAAAAA</LastTopVisibleEntry>")]
    [InlineData("<PreviousParentGroup>AAAA</PreviousParentGroup>")]
    [InlineData("<LastTopVisibleEntry></LastTopVisibleEntry>")]
    public void An_unreadable_value_is_kept(string element)
    {
        using var database = Read(element);

        Assert.Equal([ReadOnlyReason.UnreadableValue], database.ReadOnlyReasons);
        var kept = Assert.Single(database.Root.Group.UnknownElements);
        Assert.Equal(1, kept.Index);
        Assert.StartsWith($"<{kept.Name}>", element, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2024-02-29T12:34:56Z", 2024)]
    [InlineData("2024-02-29T12:34:56", 2024)]
    [InlineData("2024-02-29T14:34:56.5+02:00", 2024)]
    [InlineData("+LDk3g4AAAA=", 0)]
    [InlineData("AAAAAAAAAAA=", 1)]
    [InlineData("//////////8=", null)]
    [InlineData("/////////38=", null)]
    [InlineData("29.02.2024", null)]
    [InlineData("", null)]
    public void Times_have_two_forms(string text, int? year)
    {
        using var database = Read($"<Times><CreationTime>{text}</CreationTime></Times>");

        var created = database.Root.Group.Times!.Created;
        Assert.Equal(year is null, created is null);
        if (year is not null)
        {
            Assert.Equal(DateTimeKind.Utc, created!.Value.Kind);
            Assert.True(year == 0 || created.Value.Year == year);
            Assert.True(year != 2024 || created.Value.Hour == 12);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("<KeePassFile/>")]
    [InlineData("<KeePassFile><Meta/></KeePassFile>")]
    [InlineData("<KeePassFile><Root><Group/></Root></KeePassFile>")]
    [InlineData("<KeePassFile><Meta/><Root/></KeePassFile>")]
    [InlineData("<Other><Meta/><Root><Group/></Root></Other>")]
    [InlineData("<KeePassFile><Meta/><Root><Group/></Root></KeePassFile><More/>")]
    [InlineData("<KeePassFile><Meta/><Root><Group></Root></KeePassFile>")]
    [InlineData("<KeePassFile><Meta/><Root><Group><Name>&x;</Name></Group></Root></KeePassFile>")]
    [InlineData("<KeePassFile><Meta/><Root><Group><Name>&#0;</Name></Group></Root></KeePassFile>")]
    [InlineData("<KeePassFile><Meta/><Root><Group><Name><b/></Name></Group></Root></KeePassFile>")]
    public void A_document_without_its_structure_is_refused(string document) =>
        Assert.Equal(
            DatabaseError.InvalidContent,
            Fixture.Refusal(MockFile.Version4(document).Build())
        );

    [Theory]
    [InlineData("Protected=\"maybe\"")]
    [InlineData("Protected=\"\"")]
    [InlineData("Protected=\"1\"")]
    public void A_value_that_may_be_protected_is_refused(string attribute) =>
        Assert.Equal(
            DatabaseError.InvalidContent,
            Fixture.Refusal(
                MockFile
                    .Version4(
                        MockFile.Wrap(
                            MockFile.Entry(
                                $"<String><Key>k</Key><Value {attribute}>a</Value></String>"
                            )
                        )
                    )
                    .Build()
            )
        );

    /// <summary>To read over the mark would decrypt every later value wrong, without an error.</summary>
    [Theory]
    [InlineData("<Name Protected=\"True\">{p:mock}</Name>")]
    [InlineData("<IconID Protected=\"True\">{p:1}</IconID>")]
    [InlineData("<Times Protected=\"True\">{p:mock}</Times>")]
    public void A_protected_element_that_never_is_one_is_refused(string element) =>
        Assert.Equal(
            DatabaseError.InvalidContent,
            Fixture.Refusal(MockFile.Version4(MockFile.Wrap(element)).Build())
        );

    /// <summary>
    /// The file named by the entity exists, so a parser that follows it would put its text into the
    /// error or the model.
    /// </summary>
    [Fact]
    public void A_document_type_is_refused_and_no_file_is_read()
    {
        using var folder = new QKeyhold.Testing.TemporaryFolder();
        var path = Path.Combine(folder.Path, "mock");
        File.WriteAllText(path, "mock");
        foreach (
            var type in (string[])
                [
                    "<!DOCTYPE x>",
                    $"<!DOCTYPE KeePassFile [<!ENTITY e SYSTEM \"{new Uri(path)}\">]>",
                    $"<!DOCTYPE KeePassFile SYSTEM \"{new Uri(path)}\">",
                    "<!DOCTYPE KeePassFile [<!ENTITY a \"aaaa\"><!ENTITY e \"&a;&a;&a;&a;\">]>",
                ]
        )
        {
            Assert.Equal(
                DatabaseError.InvalidContent,
                Fixture.Refusal(MockFile.Version4(type + MockFile.Wrap("<Name>&e;</Name>")).Build())
            );
        }
    }

    [Theory]
    [InlineData("Group")]
    [InlineData("Unknown")]
    public void Deep_nesting_ends_at_the_limit(string name)
    {
        var deep = new StringBuilder();
        for (var i = 0; i < 100_000; i++)
        {
            deep.Append('<').Append(name).Append('>');
        }

        Assert.Equal(
            DatabaseError.TooLarge,
            Fixture.Refusal(MockFile.Version4(MockFile.Wrap(deep.ToString())).Build())
        );
    }

    [Fact]
    public void Elements_and_objects_end_at_the_limits()
    {
        var groups = MockFile.Version4(
            MockFile.Wrap(string.Concat(Enumerable.Repeat("<Group/>", 200)))
        );
        using var credentials = Fixture.Credentials(Fixture.Password);
        foreach (
            var limits in (KdbxLimits[])
                [new KdbxLimits { Elements = 100 }, new KdbxLimits { Objects = 100 }]
        )
        {
            Assert.Equal(
                new OpenResult.Refused(DatabaseError.TooLarge),
                Fixture.Open(groups.Build(), credentials, Engine.Reader(limits))
            );
        }
    }

    /// <summary>
    /// The parser holds a tag and a string whole, in several times their size. Values are read in
    /// parts, and have no limit but that of the file.
    /// </summary>
    [Fact]
    public void A_large_tag_or_string_ends_at_the_limit_and_a_large_value_does_not()
    {
        var limits = new KdbxLimits { StepBytes = 100_000 };
        var large = new string('a', 300_000);
        var many = string.Concat(Enumerable.Range(0, 20_000).Select(i => $" a{i}=\"\""));
        using var credentials = Fixture.Credentials(Fixture.Password);
        foreach (
            var element in (string[])
                [
                    $"<X{many}/>",
                    $"<X a=\"{large}\"/>",
                    $"<{large}/>",
                    $"<Name>{large}</Name>",
                    $"<!--{large}-->",
                    $"<?{large}?>",
                ]
        )
        {
            Assert.Equal(
                new OpenResult.Refused(DatabaseError.TooLarge),
                Fixture.Open(
                    MockFile.Version4(MockFile.Wrap(element)).Build(),
                    credentials,
                    Engine.Reader(limits)
                )
            );
        }
        var value = Assert.IsType<OpenResult.Opened>(
            Fixture.Open(
                MockFile
                    .Version4(
                        MockFile.Wrap(
                            $"<X>{large}</X>"
                                + MockFile.Entry(
                                    $"<String><Key>a</Key><Value>{large}</Value></String>"
                                        + $"<String><Key>b</Key><Value Protected=\"True\">{{p:{large}}}</Value></String>"
                                )
                        )
                    )
                    .Build(),
                credentials,
                Engine.Reader(limits)
            )
        );
        value.Database.Dispose();
    }

    [Fact]
    public void Unknown_elements_end_at_the_limit_of_objects()
    {
        using var credentials = Fixture.Credentials(Fixture.Password);
        Assert.Equal(
            new OpenResult.Refused(DatabaseError.TooLarge),
            Fixture.Open(
                MockFile
                    .Version4(MockFile.Wrap(string.Concat(Enumerable.Repeat("<X/>", 200))))
                    .Build(),
                credentials,
                Engine.Reader(new KdbxLimits { Objects = 100 })
            )
        );
    }

    [Fact]
    public void A_missing_attachment_or_identity_opens_for_reading()
    {
        using var database = Read(
            MockFile.Entry("<Binary><Key>f</Key><Value Ref=\"7\"/></Binary>")
        );
        Assert.Equal([ReadOnlyReason.MissingContent], database.ReadOnlyReasons);
        var attachment = database.Root.Group.Entries[0].Attachments[0];
        Assert.Equal((7, null), (attachment.Reference, attachment.Content));

        Assert.Equal(
            [ReadOnlyReason.MissingContent],
            MockDocument.Reasons(MockFile.Version4(MockFile.Wrap("<Entry/>")))
        );
    }

    [Fact]
    public void Attachments_of_version_3_are_read_in_each_form()
    {
        var compressed = Convert.ToBase64String(MockFile.Compress("three"u8.ToArray()));
        using var database = MockDocument.Open(
            MockFile.Version3(
                MockFile.Wrap(
                    MockFile.Entry("<Binary><Key>f</Key><Value Ref=\"5\"/></Binary>"),
                    "<HeaderHash>{hash}</HeaderHash><Binaries><Binary ID=\"5\">b25l</Binary>"
                        + "<Binary ID=\"1\" Protected=\"True\">{p:two}</Binary>"
                        + $"<Binary ID=\"2\" Compressed=\"True\">{compressed}</Binary>"
                        + "<Binary ID=\"3\" Compressed=\"True\"/></Binaries>"
                )
            )
        );

        Assert.Empty(database.ReadOnlyReasons);
        Assert.Equal(
            [(1, "two"), (2, "three"), (3, ""), (5, "one")],
            database
                .Attachments.OrderBy(each => each.Key)
                .Select(each => (each.Key, each.Value.Text()))
        );
        Assert.True(database.Attachments[1].IsProtected);
        Assert.Equal("one", database.Root.Group.Entries[0].Attachments[0].Content.Text());
    }

    [Fact]
    public void Version_3_checks_the_header_by_the_hash_in_the_document()
    {
        // Without the hash, another key of the protected values would show wrong ones.
        Assert.Equal(
            DatabaseError.InvalidContent,
            Fixture.Refusal(
                MockFile.Version3(MockFile.Wrap("")).With(8, MockFile.Repeat(0x99, 64)).Build()
            )
        );
        foreach (var hash in (string[])["", "AAAA", Convert.ToBase64String(new byte[32])])
        {
            Assert.Equal(
                DatabaseError.DamagedHeader,
                Fixture.Refusal(
                    MockFile.Version3(MockFile.Wrap("", $"<HeaderHash>{hash}</HeaderHash>")).Build()
                )
            );
        }
    }

    /// <summary>KeePassDX writes it in every version. The HMAC has proven the header already.</summary>
    [Fact]
    public void Version_4_takes_the_hash_of_the_header_as_known()
    {
        foreach (var hash in (string[])["{hash}", "", Convert.ToBase64String(new byte[32])])
        {
            var element = $"<HeaderHash>{hash}</HeaderHash>";
            Assert.Empty(MockDocument.Reasons(MockFile.Version4(MockFile.Wrap("", element))));
            Assert.Equal(
                [ReadOnlyReason.UnknownContent],
                MockDocument.Reasons(MockFile.Version4(MockFile.Wrap("", element + element)))
            );
        }
    }

    [Fact]
    public void The_inner_header_is_read_or_refused()
    {
        var file = MockFile.Version4(
            MockFile.Wrap(MockFile.Entry("<Binary><Key>f</Key><Value Ref=\"1\"/></Binary>"))
        );
        file.InnerFields.Add((3, [0, (byte)'a']));
        file.InnerFields.Add((3, [1, (byte)'b']));
        file.InnerFields.Add((77, [9]));
        using var database = MockDocument.Open(file);
        Assert.Empty(database.ReadOnlyReasons);
        Assert.Equal("b", database.Root.Group.Entries[0].Attachments[0].Content.Text());
        Assert.Equal(77, Assert.Single(database.UnknownInnerFields).Id);

        Assert.Equal(DatabaseError.InvalidContent, Inner(fields => fields.RemoveAt(0)));
        Assert.Equal(DatabaseError.InvalidContent, Inner(fields => fields.RemoveAt(1)));
        Assert.Equal(DatabaseError.InvalidContent, Inner(fields => fields.Add(fields[0])));
        Assert.Equal(DatabaseError.InvalidContent, Inner(fields => fields.Add(fields[1])));
        Assert.Equal(DatabaseError.InvalidContent, Inner(fields => fields.Add((3, []))));
        Assert.Equal(
            DatabaseError.UnsupportedInnerCipher,
            Inner(fields => fields[0] = (1, MockFile.Int32(1)))
        );
        Assert.Equal(
            [ReadOnlyReason.UnknownInnerHeaderItem],
            Flags(fields => fields.Add((3, [2, 0])))
        );
    }

    private static DatabaseError Inner(Action<List<(byte, byte[])>> change)
    {
        var file = MockFile.Version4();
        change(file.InnerFields);
        return Fixture.Refusal(file.Build());
    }

    private static IReadOnlyList<ReadOnlyReason> Flags(Action<List<(byte, byte[])>> change)
    {
        var file = MockFile.Version4();
        change(file.InnerFields);
        return MockDocument.Reasons(file);
    }

    private static (int, string) Place(KdbxNode node)
    {
        var element = Assert.Single(node.UnknownElements);
        return (element.Index, element.Name);
    }

    private static KdbxDatabase Read(string inGroup, string inMeta = "", string inRoot = "") =>
        MockDocument.Open(MockFile.Version4(MockFile.Wrap(inGroup, inMeta, inRoot)));
}
