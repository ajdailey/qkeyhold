using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>New and changed entries.</summary>
public sealed class EntryEditTests : EditTest
{
    [Fact]
    public void An_entry_is_added_with_times_and_identity()
    {
        var entry = Entry("a");

        Assert.Same(entry, Assert.Single(Root.Entries));
        Assert.NotEqual(Guid.Empty, entry.Id);
        Assert.Null(entry.History);
        var times = entry.Times!;
        Assert.Equal(
            (Clock.Seconds, Clock.Seconds, Clock.Seconds, false),
            (times.Created, times.Modified, times.LocationChanged, times.Expires)
        );
        Assert.Equal("a", MockContent.Field(entry, "Title").Text());
    }

    [Fact]
    public void A_change_keeps_the_old_content_as_a_version()
    {
        var entry = Entry("a", ("Password", "old", true));
        var created = Clock.Seconds;
        Later();

        Assert.True(Editor.Change(entry, draft =>
            {
                Mock.Set(draft, "Password", "new", true);
                Mock.Set(draft, "Extra", "value");
                draft.Icon = 3;
                draft.Tags = "x;y";
                draft.OverrideUrl = "cmd://x";
                draft.ForegroundColor = "#010203";
                draft.BackgroundColor = "#040506";
                draft.QualityCheck = false;
                draft.Expiry = Clock.Now.AddDays(1);
                draft.AutoTypeEnabled = true;
                draft.AutoTypeSequence = "{ENTER}";
                draft.SetAutoTypeWindows([("W", "S")]);
            }));

        Assert.Equal(
            (created, Clock.Seconds),
            (entry.Times!.Created!.Value, entry.Times.Modified!.Value)
        );
        Assert.Equal(Clock.Seconds.AddDays(1), entry.Times.Expiry);
        Assert.True(entry.Times.Expires);
        Assert.Equal("new", MockContent.Field(entry, "Password").Text());
        Assert.Equal(
            ("W", "S"),
            (entry.AutoType!.Windows[0].Window, entry.AutoType.Windows[0].Sequence)
        );
        var old = Assert.Single(entry.History!.Items);
        Assert.Equal((entry.Id, created), (old.Id, old.Times!.Modified!.Value));
        Assert.Equal("old", MockContent.Field(old, "Password").Text());
        Assert.Equal((2, 0, null, null), (old.Fields.Count, old.Icon, old.Tags, old.AutoType));
        Assert.Null(old.History);
    }

    [Fact]
    public void The_same_content_makes_no_version()
    {
        var entry = Entry("a");
        Editor.Change(entry, draft => draft.SetAutoTypeWindows([("W", "S")]));
        Mock.Attach(Editor, entry, "f", [1, 2]);
        var versions = entry.History!.Items.Count;
        Later();

        Assert.False(Editor.Change(entry, draft =>
            {
                Mock.Set(draft, "Title", "a");
                draft.Icon = 0;
                draft.Tags = null;
                draft.Expiry = null;
                draft.SetAutoTypeWindows([("W", "S")]);
                using var same = new SecretBytes([1, 2]);
                draft.SetAttachment("f", same, isProtected: false);
            }));

        Assert.Equal(versions, entry.History.Items.Count);
        Assert.NotEqual(Clock.Seconds, entry.Times!.Modified);
        Assert.False(Editor.Change(Root, draft => draft.Name = "Root"));
    }

    /// <summary>The draft is a copy, so a failure in the middle changes nothing.</summary>
    [Fact]
    public void A_change_that_fails_changes_nothing()
    {
        var entry = Entry("a");
        using var before = Saved.Reopened(Database);

        Assert.Throws<EditException>(() => Editor.Change(entry, draft =>
            {
                Mock.Set(draft, "Title", "b");
                draft.RemoveField("missing");
            }));
        Assert.Throws<InvalidOperationException>(() => Editor.Change(Root, draft =>
            {
                draft.Name = "b";
                draft.Expiry = Clock.Now;
                throw new InvalidOperationException();
            }));
        Assert.Throws<InvalidOperationException>(() =>
            Editor.AddEntry(Root, _ => throw new InvalidOperationException())
        );

        Assert.Empty(ModelComparison.Differences(before, Database));
    }

    [Fact]
    public void Fields_and_attachments_are_renamed_and_removed()
    {
        var entry = Entry("a", ("One", "1", true), ("Two", "2", false));
        Mock.Attach(Editor, entry, "f", [1]);
        Mock.Attach(Editor, entry, "g", [2]);

        Refused(EditError.NameExists, () =>
            Editor.Change(entry, draft => draft.RenameField("One", "Two"))
        );
        Refused(EditError.NameExists, () =>
            Editor.Change(entry, draft => draft.RenameAttachment("f", "g"))
        );
        Refused(EditError.InvalidText, () =>
            Editor.Change(entry, draft => draft.RenameField("One", ""))
        );
        Editor.Change(entry, draft =>
        {
            draft.RenameField("One", "Three");
            draft.RemoveField("Two");
            draft.RenameAttachment("f", "h");
            draft.RemoveAttachment("g");
        });

        Assert.Equal(["Title", "Three"], entry.Fields.Select(field => field.Key));
        Assert.True(MockContent.Field(entry, "Three").IsProtected);
        Assert.Equal("h", Assert.Single(entry.Attachments).Name);
        Assert.Equal(["f", "g"], entry.History!.Items[^1].Attachments.Select(each => each.Name));
    }

    [Fact]
    public void Entries_share_the_same_attachment()
    {
        var one = Entry("a");
        var two = Entry("b");
        Mock.Attach(Editor, one, "f", [1, 2, 3]);
        Mock.Attach(Editor, two, "g", [1, 2, 3]);
        Mock.Attach(Editor, two, "h", [1, 2, 4]);

        Assert.Same(one.Attachments[0].Content, two.Attachments[0].Content);
        using var again = Saved.Reopened(Database);
        Assert.Equal(2, again.Attachments.Count);

        // Changed for one entry, the other keeps it.
        Mock.Attach(Editor, one, "f", [9]);
        Assert.Equal((byte[])[1, 2, 3], two.Attachments[0].Content!.Bytes());
    }

    [Theory]
    [InlineData("\0")]
    [InlineData("\u0001")]
    [InlineData("\uffff")]
    public void A_text_the_format_cannot_store_is_refused(string text)
    {
        var entry = Entry("a");
        Refused(EditError.InvalidText, () => Editor.AddGroup(Root, text));
        Refused(EditError.InvalidText, () => Mock.Set(Editor, entry, "Title", text));
        Refused(EditError.InvalidText, () => Mock.Set(Editor, entry, text, "a", true));
        Refused(EditError.InvalidText, () => Editor.Change(entry, draft => draft.Tags = text));
        Refused(EditError.InvalidText, () => Editor.Change(Root, draft => draft.Notes = text));
        // Protected, it is encoded.
        Assert.True(Mock.Set(Editor, entry, "Hidden", text, true));
    }

    [Fact]
    public void Half_a_character_is_refused()
    {
        var entry = Entry("a");
        const string Text = "a\ud800";
        Refused(EditError.InvalidText, () => Mock.Set(Editor, entry, "Title", Text));
        Refused(EditError.InvalidText, () => Mock.Set(Editor, entry, "Title", Text, true));
    }

    [Fact]
    public void A_value_the_format_does_not_have_is_refused()
    {
        var entry = Entry("a");
        Refused(EditError.InvalidValue, () => Editor.Change(entry, draft => draft.Icon = -1));
        Refused(EditError.InvalidValue, () => Editor.Change(Root, draft => draft.Icon = -1));
        Refused(EditError.InvalidValue, () =>
            Editor.Change(Root, draft => draft.EnableAutoType = (KdbxInherited)3)
        );
        Refused(EditError.InvalidValue, () =>
            Editor.Change(Root, draft => draft.EnableSearching = (KdbxInherited)3)
        );
        Assert.Null(entry.History);
    }

    /// <summary>
    /// What other programs added stays in the entry, in its new version and in a copy, at its place.
    /// </summary>
    [Fact]
    public void Unknown_content_survives_every_edit()
    {
        const string Unknown =
            "<Mock b=\"2&#xA;\" a=\"1\" x:c=\"\" xmlns:x=\"mock\">t<Inner Protected=\"True\">{p:secret}</Inner> </Mock>";
        using var database = MockDocument.Open(FullDocument.File(Unknown));
        using var expected = MockDocument.Open(FullDocument.File(Unknown));
        Assert.Empty(database.ReadOnlyReasons);
        var editor = Mock.Editor(database);
        var root = database.Root.Group;
        var entry = root.Entries[0];
        var versions = entry.History!.Items.Count;

        Mock.Set(editor, entry, "Title", "new");
        editor.Change(entry, draft =>
        {
            Mock.Set(draft, "Password", "new", true);
            draft.SetAutoTypeWindows([("W*", "other"), ("added", "")]);
            using var data = new SecretText("new");
            draft.SetCustomData("Mock", data);
            draft.Expiry = null;
        });
        editor.Change(root, draft => draft.Name = "new");
        editor.Change(draft => draft.Name = "new");
        var copy = editor.Duplicate(entry);
        var below = editor.Duplicate(root.Groups[0]);
        editor.RestoreVersion(entry, entry.History.Items[versions]);
        editor.Move(entry, root.Groups[0]);

        using var again = Saved.Reopened(database);

        Assert.Empty(ModelComparison.Differences(database, again));
        var was = expected.Root.Group.Entries[0];
        var moved = again.Root.Group.Groups[0].Entries[0];
        foreach (
            var version in (KdbxEntry[])
                [
                    moved,
                    .. moved.History!.Items.Skip(versions),
                    again.Root.Group.Entries.Single(each => each.Id == copy.Id),
                ]
        )
        {
            Same(was, version);
            Same(was.Times!, version.Times!);
            Same(was.AutoType!, version.AutoType!);
            Same(was.AutoType!.Windows[0], version.AutoType!.Windows[0]);
            Same(was.CustomData!, version.CustomData!);
            Same(was.CustomData!.Items[0], version.CustomData!.Items[0]);
            Same(was.Fields[0], version.Fields[0]);
            Same(was.Attachments[0], version.Attachments[0]);
        }
        Same(was.History!, moved.History!);
        Same(expected, again);
        Same(expected.Meta, again.Meta);
        Same(expected.Meta.CustomIcons!.Items[0], again.Meta.CustomIcons!.Items[0]);
        Same(expected.Root, again.Root);
        Same(expected.Root.Group.Groups[0], again.Root.Group.Groups[0]);
        Same(
            expected.Root.Group.Groups[0],
            again.Root.Group.Groups.Single(each => each.Id == below.Id)
        );

        static void Same(KdbxNode expected, KdbxNode actual)
        {
            Assert.NotEmpty(expected.UnknownElements);
            Assert.Equal(
                expected.UnknownElements.Select(Text),
                actual.UnknownElements.Select(Text)
            );
        }

        // With its place, the order of its attributes and what is protected in it.
        static string Text(UnknownElement element) =>
            $"{element.Index} {element.Name} {string.Join(' ', element.Attributes.Select(each => $"{each.Name}={each.Value}"))} "
            + string.Concat(
                element.Content.Select(part =>
                    part.Element is { } below
                        ? $"[{Text(below)}]"
                        : $"{(part.Text!.IsProtected ? "hidden" : "")}'{part.Text.Text()}'"
                )
            );
    }

    /// <summary>
    /// Two windows can have the same title. Each keeps its own unknown content, whatever the order, and
    /// one more of that title gets none.
    /// </summary>
    [Fact]
    public void Windows_of_the_same_title_keep_their_own_unknown_content()
    {
        static string Window(string title, string sequence, string mock) =>
            $"<Association><Window>{title}</Window><KeystrokeSequence>{sequence}</KeystrokeSequence>"
            + $"<{mock}/></Association>";
        using var database = MockDocument.Open(
            MockFile.Version4(
                MockFile.Wrap(
                    MockFile.Entry(
                        $"<AutoType>{Window("w", "1", "A")}{Window("w", "2", "B")}"
                            + $"{Window("w", "3", "C")}{Window("x", "4", "D")}</AutoType>"
                    )
                )
            )
        );
        var entry = database.Root.Group.Entries[0];

        Mock.Editor(database)
            .Change(entry, draft =>
                draft.SetAutoTypeWindows([
                    ("w", "new"),
                    ("w", "2"),
                    ("w", "1"),
                    ("w", "2"),
                    ("w", "2"),
                    ("y", "4"),
                ])
            );

        // The first takes the one of its title that no other has, the fourth and later get none.
        Assert.Equal(
            ["C", "B", "A", "", "", ""],
            entry.AutoType!.Windows.Select(window =>
                string.Concat(window.UnknownElements.Select(each => each.Name))
            )
        );
    }
}
