using System.Globalization;
using System.Text;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The list of a database for browsing.</summary>
public sealed class ListTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("keepass-40-aes-argon2id-password.kdbx")]
    [InlineData("keepass-31-aes-aeskdf-password.kdbx")]
    public void A_file_of_KeePass_lists_groups_and_entries_in_its_order(string name)
    {
        using var database = Fixture.Open(name, Fixture.Password);

        var list = database.List(Cancel)!;

        Assert.Equal(
            [
                ("Mock root", -1, 0, 3),
                ("Nested", 0, 1, 1),
                (list.Groups[2].Name, 1, 2, 1),
                ("Deepest", 2, 3, 1),
                ("Empty", 0, 1, 0),
                ("Bin", 0, 1, 1),
            ],
            list.Groups.Select(group => (group.Name, group.Parent, group.Level, group.Count))
        );
        Assert.Equal([0, 0, 3, 5], list.Entries.Select(entry => entry.Group));
        Assert.Same(list.Groups[5], list.Bin);
        var first = list.Entries[0];
        Assert.Equal("Everything", Text(first.Title));
        Assert.Equal("mock-user", Text(first.UserName));
        Assert.Equal("https://example.invalid/?a=1&b=<2>", Text(first.Address));
        Assert.Equal(HiddenParts.None, first.Hidden);
        Assert.Equal((1, 3), (first.Icon, first.Attachments));
        Assert.NotNull(first.OwnIcon);
        Assert.Equal(new DateTime(2024, 2, 29, 12, 34, 56, DateTimeKind.Utc), first.Expiry);
        Assert.Equal(database.Revision, list.Revision);
    }

    [Fact]
    public void The_details_have_names_and_marks_and_no_value()
    {
        using var database = Fixture.Open(
            "keepass-40-aes-argon2id-password.kdbx",
            Fixture.Password
        );
        var list = database.List(Cancel)!;

        var details = list.Describe(list.Entries[0], Cancel)!;

        Assert.Equal("First line\nSecond\tline", Text(details.Notes));
        Assert.False(details.HidesNotes);
        Assert.Equal(
            [
                ("Blanks", false),
                ("Empty", false),
                ("Empty hidden", true),
                ("Hidden", true),
                ("Hidden lines", true),
                ("Invisible", false),
                ("Invisible hidden", true),
                ("Only blanks", false),
                ("Plain", false),
            ],
            details
                .Fields.Select(field => (field.Name, field.IsProtected))
                .OrderBy(field => field.Name, StringComparer.Ordinal)
        );
        Assert.Equal(
            [("a.txt", 15L), ("hidden.bin", 3000L), ("same.txt", 15L)],
            details
                .Attachments.Select(each => (each.Name, each.Size!.Value))
                .OrderBy(each => each.Name, StringComparer.Ordinal)
        );
        using var password = list.ReadField(details.PasswordField!)!;
        Assert.Equal("mock-p\u00e4ss-\u5bc6\u7801-\U0001F600", password.Span.ToString());
        using var hidden = list.ReadField(details.Fields.Single(field => field.Name == "Hidden"))!;
        Assert.Equal("hidden value", hidden.Span.ToString());
    }

    /// <summary>The bin counts for itself, not for the groups around it.</summary>
    [Fact]
    public void A_group_lists_its_subgroups_and_not_the_bin()
    {
        using var database = Open(
            "<Name>Root</Name>"
                + Entry("r")
                + Group("A", Entry("a") + Group("B", Entry("b1") + Entry("b2")))
                + Group(
                    "C",
                    Group("Bin", Entry("t") + Group("Old", Entry("o")), BinId) + Entry("c")
                ),
            Bin
        );
        var list = database.List(Cancel)!;

        Assert.Equal(
            [("Root", 5), ("A", 3), ("B", 2), ("C", 1), ("Bin", 2), ("Old", 1)],
            list.Groups.Select(group => (group.Name, group.Count))
        );
        Assert.Equal(["r", "a", "b1", "b2", "c"], Listed(list, 0));
        Assert.Equal(["a", "b1", "b2"], Listed(list, 1));
        Assert.Equal(["c"], Listed(list, 3));
        Assert.Equal(["t", "o"], Listed(list, 4));
        Assert.Equal(["o"], Listed(list, 5));
        Assert.All(list.Groups, group =>
            Assert.Equal(group.Count, Listed(list, group.Index).Length)
        );
        Assert.All(list.Groups, group => Assert.Equal(group.Name == "Bin", group.IsBin));
    }

    /// <summary>A program that asks to hide a user name must not find it in the list.</summary>
    [Fact]
    public void A_protected_field_is_named_and_not_given_but_the_title_is()
    {
        using var database = Open(
            "<Entry>"
                + Field("Title", "{p:a}", isProtected: true)
                + Field("UserName", "{p:b}", isProtected: true)
                + Field("URL", "{p:c}", isProtected: true)
                + Field("Notes", "{p:d}", isProtected: true)
                + "</Entry>"
        );
        var list = database.List(Cancel)!;
        var entry = Assert.Single(list.Entries);

        Assert.Equal(HiddenParts.UserName | HiddenParts.Address, entry.Hidden);
        Assert.Equal("a", Text(entry.Title));
        Assert.Equal((null, null), (entry.UserName, entry.Address));
        var details = list.Describe(entry, Cancel)!;
        Assert.Null(details.Notes);
        Assert.True(details.HidesNotes);
        Assert.Null(details.PasswordField);
        Assert.Empty(details.Fields);
    }

    [Fact]
    public void Of_two_fields_with_one_name_the_first_counts_and_the_other_is_listed()
    {
        using var database = Open(
            "<Entry>"
                + Field("Title", "one")
                + Field("Title", "two")
                + Field("Password", "{p:one}", isProtected: true)
                + Field("Password", "{p:two}", isProtected: true)
                + "</Entry>"
        );
        var list = database.List(Cancel)!;
        var details = list.Describe(list.Entries[0], Cancel)!;

        Assert.Equal("one", Text(list.Entries[0].Title));
        Assert.Equal(["Title", "Password"], details.Fields.Select(field => field.Name));
        using var first = list.ReadField(details.PasswordField!)!;
        using var second = list.ReadField(details.Fields[1])!;
        Assert.Equal(("one", "two"), (first.Span.ToString(), second.Span.ToString()));
    }

    [Fact]
    public void An_expiry_that_is_off_is_none()
    {
        using var database = Open(
            "<Entry><Times><Expires>False</Expires>"
                + "<ExpiryTime>2020-01-01T00:00:00Z</ExpiryTime></Times></Entry>"
        );

        Assert.Null(database.List(Cancel)!.Entries[0].Expiry);
    }

    [Fact]
    public void After_an_edit_the_list_gives_nothing()
    {
        using var database = Mock.New();
        var editor = Mock.Editor(database);
        var entry = Mock.Entry(editor, database.Root.Group, ("Password", "mock", true));
        var list = database.List(Cancel)!;
        var field = list.Describe(list.Entries[0], Cancel)!.PasswordField!;

        Mock.Set(editor, entry, "Title", "new");

        Assert.Null(list.Describe(list.Entries[0], Cancel));
        Assert.Null(list.ReadField(field));
        Assert.NotNull(database.List(Cancel));
    }

    /// <summary>The draft runs in the middle of an edit.</summary>
    [Fact]
    public void During_an_edit_there_is_no_list()
    {
        using var database = Mock.New();
        var editor = Mock.Editor(database);
        var before = database.List(Cancel)!;
        editor.AddEntry(database.Root.Group, _ =>
        {
            Assert.Null(database.List(Cancel));
        });

        Assert.Empty(before.Entries);
    }

    [Fact]
    public void After_a_dispose_every_text_is_gone()
    {
        var database = Fixture.Open("keepass-40-aes-argon2id-password.kdbx", Fixture.Password);
        var list = database.List(Cancel)!;
        var entry = list.Entries[0];
        var details = list.Describe(entry, Cancel)!;

        database.Dispose();

        Assert.True(database.Pool.IsCleared);
        Assert.Throws<ObjectDisposedException>(() => entry.Title!.CopyTo(new char[9]));
        Assert.Throws<ObjectDisposedException>(() => details.Notes!.CopyTo(new char[9]));
        Assert.Throws<ObjectDisposedException>(() => list.Describe(entry, Cancel));
        Assert.Throws<ObjectDisposedException>(() => list.ReadField(details.PasswordField!));
        Assert.Throws<ObjectDisposedException>(() => database.List(Cancel));
    }

    [Fact]
    public void A_copy_takes_what_fits_and_never_half_a_character()
    {
        using var database = Open("<Entry>" + Field("Title", "ab\U0001F600cd") + "</Entry>");
        var title = database.List(Cancel)!.Entries[0].Title!;
        var target = new char[8];

        Assert.Equal(6, title.CopyTo(target));
        Assert.Equal("ab\U0001F600cd", new string(target, 0, 6));
        Assert.Equal(2, title.CopyTo(target.AsSpan(0, 3)));
        Assert.Equal(0, title.CopyTo([]));
    }

    /// <summary>What the list and the details have as strings, which nothing can clear.</summary>
    [Fact]
    public void Only_names_and_tags_are_strings() =>
        Assert.Equal(
            ["AttachmentItem.Name", "EntryItem.Tags", "FieldItem.Name", "GroupItem.Name"],
            new[]
            {
                typeof(DatabaseList),
                typeof(GroupItem),
                typeof(EntryItem),
                typeof(EntryDetails),
                typeof(FieldItem),
                typeof(AttachmentItem),
            }
                .SelectMany(type => type.GetProperties())
                .Where(property => property.PropertyType == typeof(string))
                .Select(property => $"{property.DeclaringType!.Name}.{property.Name}")
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void A_cancel_ends_the_list()
    {
        using var database = Mock.New();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => database.List(cancel.Token));
        Assert.NotNull(database.List(Cancel));
    }

    private const string BinId = "BQAAAAAAAAAAAAAAAAAAAA==";

    private const string Bin = $"<RecycleBinUUID>{BinId}</RecycleBinUUID>";

    private static string[] Listed(DatabaseList list, int group) =>
        [
            .. list
                .Entries.Where(entry => list.Lists(list.Groups[group], entry.Index))
                .Select(entry => Text(entry.Title)),
        ];

    private static string Group(string name, string content, string? id = null) =>
        $"<Group>{(id is null ? "" : $"<UUID>{id}</UUID>")}<Name>{name}</Name>{content}</Group>";

    private static string Entry(string title) => $"<Entry>{Field("Title", title)}</Entry>";

    private static string Field(string name, string value, bool isProtected = false) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"<String><Key>{name}</Key><Value Protected=\"{isProtected}\">{value}</Value></String>"
        );

    private static KdbxDatabase Open(string inGroup, string inMeta = "") =>
        MockDocument.Open(MockFile.Version4(MockFile.Wrap(inGroup, inMeta)));

    private static string Text(IPrivateText? text)
    {
        var target = new char[1000];
        return new StringBuilder().Append(target, 0, text!.CopyTo(target)).ToString();
    }
}
