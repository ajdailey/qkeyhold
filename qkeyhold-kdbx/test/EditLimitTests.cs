using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What an edit may take, and what is refused.</summary>
public sealed class EditLimitTests : EditTest
{
    /// <summary>The deepest tree still opens, with an entry that has every part.</summary>
    [Fact]
    public void Groups_are_nested_no_deeper_than_the_reader_takes()
    {
        var deepest = Root;
        for (var level = 1; level < GroupTree.MostLevels; level++)
        {
            deepest = Editor.AddGroup(deepest, "g");
        }
        var entry = Mock.Entry(Editor, deepest, ("Title", "a", false));
        Editor.Change(entry, draft => draft.SetAutoTypeWindows([("W", "S")]));
        Mock.Set(Editor, entry, "Title", "b");

        Refused(EditError.TooDeep, () => Editor.AddGroup(deepest, "g"));
        var pair = Editor.AddGroup(Root, "pair");
        Editor.AddGroup(pair, "below");
        var parent = Root;
        while (parent.Groups[0] != deepest)
        {
            parent = parent.Groups[0];
        }
        Refused(EditError.TooDeep, () => Editor.Move(pair, parent));
        // In a bin the highest tree would be one level deeper.
        Refused(EditError.TooDeep, () => Editor.Recycle(Root.Groups[0], "Bin"));
        Assert.Equal(2, Root.Groups.Count);
    }

    [Fact]
    public void ADatabase_for_reading_only_is_not_changed()
    {
        using var database = MockDocument.Open(
            MockFile.Version4(MockFile.Wrap("<IconID>x</IconID>"))
        );
        Refused(EditError.ReadOnly, () => Mock.Editor(database).AddGroup(database.Root.Group, "a"));
    }

    /// <summary>What an edit adds counts as what a file brings in.</summary>
    [Fact]
    public void An_edit_beyond_the_memory_limit_is_refused()
    {
        using var database = Mock.New(new KdbxLimits { RetainedBytes = 200_000 });
        var editor = Mock.Editor(database);
        var entry = Mock.Entry(editor, database.Root.Group, ("Title", "a", false));

        Refused(EditError.TooLarge, () =>
            Mock.Set(editor, entry, "Title", new string('a', 300_000))
        );
        Assert.Equal("a", MockContent.Field(entry, "Title").Text());
        Assert.Null(entry.History);
        // What was refused takes no room.
        Assert.True(Mock.Set(editor, entry, "Title", "b"));
        Refused(EditError.TooLarge, () =>
        {
            while (true)
            {
                editor.Duplicate(entry);
            }
        });
        using var again = Saved.Reopened(database);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>Each edit takes a tenth of the memory and then throws.</summary>
    [Fact]
    public void An_edit_that_throws_takes_no_memory()
    {
        using var database = Mock.New(new KdbxLimits { RetainedBytes = 1_000_000 });
        var editor = Mock.Editor(database);
        var entry = Mock.Entry(editor, database.Root.Group, ("Title", "a", false));
        var secret = new string('s', 50_000);
        for (var i = 0; i < 30; i++)
        {
            Assert.Throws<FormatException>(() => editor.AddEntry(database.Root.Group, draft =>
                {
                    draft.Tags = new string('t', 25_000);
                    Mock.Set(draft, "Password", secret, true);
                    Mock.Set(draft, "Short", "short", true);
                    throw new FormatException();
                }));
            Refused(EditError.NotFound, () =>
                editor.Change(entry, draft =>
                {
                    Mock.Set(draft, "Password", secret, true);
                    draft.RemoveField("missing");
                })
            );
        }

        Mock.Set(editor, entry, "Password", secret, true);

        Assert.Equal(secret, MockContent.Field(entry, "Password").Text());
        Assert.Equal("a", MockContent.Field(entry, "Title").Text());
        using var again = Saved.Reopened(database);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>Otherwise a full database could never become smaller.</summary>
    [Fact]
    public void At_the_memory_limit_deleting_is_possible()
    {
        using var database = Mock.New(new KdbxLimits { RetainedBytes = 100_000 });
        var editor = Mock.Editor(database);
        var root = database.Root.Group;
        var entry = Mock.Entry(editor, root, ("Title", "a", false));
        Mock.Set(editor, entry, "Title", "b");
        editor.Recycle(Mock.Entry(editor, root, ("Title", "c", false)), "Bin");
        var group = editor.AddGroup(root, "g");
        Refused(EditError.TooLarge, () =>
        {
            while (true)
            {
                editor.AddGroup(group, "");
            }
        });

        Assert.True(editor.EmptyBin());
        editor.DeleteVersion(entry, entry.History!.Items[0]);
        editor.Delete(group);
        editor.Delete(entry);

        Assert.Single(root.Groups);
        Assert.Empty(root.Entries);
        Refused(EditError.TooLarge, () => editor.AddGroup(root, ""));
        using var again = Saved.Reopened(database);
        Assert.Empty(ModelComparison.Differences(database, again));
    }

    /// <summary>
    /// Each kind of edit until the first is refused. The save works then, and would not with one more.
    /// Whatever only removes still works and makes room.
    /// </summary>
    [Theory]
    [InlineData("entry")]
    [InlineData("group")]
    [InlineData("field")]
    [InlineData("version")]
    [InlineData("attachment")]
    [InlineData("copy")]
    [InlineData("custom")]
    [InlineData("bin")]
    public void Edits_beyond_a_count_are_refused_and_deleting_makes_room(string kind)
    {
        foreach (
            var limits in (KdbxLimits[])
                [
                    new() { Objects = 20 },
                    new() { Objects = 21 },
                    new() { Elements = 400 },
                    new() { Elements = 401 },
                ]
        )
        {
            if (kind == "field" && limits.Objects < 100)
            {
                // Only the elements limit fields.
                continue;
            }
            using var database = Mock.New(limits);
            var editor = Mock.Editor(database);
            editor.SetHistoryLimits(-1, -1);
            var root = database.Root.Group;
            var entry = Mock.Entry(editor, root, ("Title", "a", false));
            Mock.Set(editor, entry, "Title", "b");
            var group = editor.AddGroup(root, "g");
            Mock.Entry(editor, group, ("Title", "c", false));
            editor.Change(root, draft => SetData(draft, "item"));
            var made = 0;

            Refused(EditError.TooLarge, () =>
            {
                while (true)
                {
                    Assert.InRange(made++, 0, 1000);
                    Add();
                }
            });

            Assert.True(Saved.Fits(database, limits));
            editor.Change(root, draft => draft.RemoveCustomData("item"));
            editor.DeleteVersion(entry, entry.History!.Items[0]);
            Assert.True(Saved.Fits(database, limits));
            editor.Delete(group.Groups.Count > 0 ? group.Groups[^1] : editor.AddGroup(root, ""));
            editor.Delete(group.Entries[0]);
            Assert.True(Saved.Fits(database, limits));
            editor.Delete(entry);
            Assert.True(Saved.Fits(database, limits));
            Mock.Entry(editor, root, ("Title", "d", false));
            Assert.True(Saved.Fits(database, limits));

            void Add()
            {
                var name = $"n{made}";
                switch (kind)
                {
                    case "entry":
                        editor.AddEntry(group, _ => { });
                        break;
                    case "group":
                        editor.AddGroup(group, "");
                        break;
                    case "field":
                        editor.AddEntry(group, draft =>
                        {
                            for (var i = 0; i < made; i++)
                            {
                                Mock.Set(draft, $"f{i}", "");
                            }
                        });
                        break;
                    case "version":
                        Mock.Set(editor, entry, "Title", name);
                        break;
                    case "attachment":
                        Mock.Attach(editor, entry, name, [1]);
                        break;
                    case "copy":
                        editor.Duplicate(group);
                        break;
                    case "custom":
                        editor.Change((DatabaseDraft draft) => SetData(draft, name));
                        break;
                    default:
                        editor.Recycle(Mock.Entry(editor, root, ("Title", name, false)), "Bin");
                        break;
                }
            }
        }
    }

    private static void SetData(Draft draft, string name)
    {
        using var text = new SecretText("v");
        draft.SetCustomData(name, text);
    }

    /// <summary>
    /// The count of the edits is that of the writer, for a document with everything the format has.
    /// </summary>
    [Fact]
    public void The_edits_count_as_the_writer_does()
    {
        using var database = MockDocument.Open(FullDocument.File("<Mock a=\"1\">t<Inner/></Mock>"));
        var elements = (int)ModelCount.Of(database).Elements;

        Assert.True(Saved.Fits(database, new KdbxLimits { Elements = elements }));
        Assert.False(Saved.Fits(database, new KdbxLimits { Elements = elements - 1 }));
    }

    /// <summary>Unknown elements count with each copy of what holds them.</summary>
    [Fact]
    public void Copies_of_unknown_elements_are_counted()
    {
        var limits = new KdbxLimits { Objects = 20 };
        using var database = MockDocument.Open(
            MockFile.Version4(MockFile.Wrap(MockFile.Entry("<Mock><A/><B/></Mock>"))).Build(),
            limits
        );
        var editor = Mock.Editor(database);
        for (var i = 0; i < 5; i++)
        {
            editor.Duplicate(database.Root.Group.Entries[0]);
        }

        Refused(EditError.TooLarge, () => editor.Duplicate(database.Root.Group.Entries[0]));
        Assert.True(Saved.Fits(database, limits));
    }

    /// <summary>
    /// Versions share a value, which each of them writes. Only the save sees that size, and deleting
    /// makes it work again.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void After_a_save_that_was_too_large_deleting_makes_the_next_one_work(bool versions)
    {
        var limits = new KdbxLimits { ExpandedBytes = 200_000 };
        using var database = Mock.New(limits);
        var editor = Mock.Editor(database);
        editor.SetHistoryLimits(-1, -1);
        var root = database.Root.Group;
        var entry = Mock.Entry(editor, root, ("Notes", new string('n', 30_000), true));
        for (var i = 1; i <= 8; i++)
        {
            var icon = i;
            if (versions)
            {
                editor.Change(entry, draft => draft.Icon = icon);
            }
            else
            {
                editor.Duplicate(entry);
            }
        }
        Assert.False(Saved.Fits(database, limits));

        for (var i = 0; i < 5; i++)
        {
            if (versions)
            {
                editor.DeleteVersion(entry, entry.History!.Items[0]);
            }
            else
            {
                editor.Delete(root.Entries[^1]);
            }
        }

        Assert.True(Saved.Fits(database, limits));
    }

    /// <summary>A file can nest deeper than an edit may. An edit that a save would refuse is refused.</summary>
    /// <param name="first">The first of seven depths.</param>
    /// <param name="expected">How many edits are refused at them.</param>
    [Theory]
    [InlineData(240, 0)]
    [InlineData(247, 12)]
    public void An_edit_too_deep_for_a_save_is_refused(int first, int expected)
    {
        var refused = 0;
        for (var levels = first; levels < first + 7; levels++)
        {
            using var database = Nested(levels, "<Times/>");
            var editor = Mock.Editor(database);
            var deepest = database.Root.Group;
            while (deepest.Groups.Count > 0)
            {
                deepest = deepest.Groups[0];
            }
            foreach (
                var edit in (Action[])
                    [
                        () => editor.AddEntry(deepest, _ => { }),
                        () => editor.Change(deepest, draft => draft.Name = "a"),
                        () => Mock.Set(editor, deepest.Entries[0], "Title", "a"),
                        () =>
                            editor.Change(deepest.Entries[0], draft =>
                                draft.SetAutoTypeWindows([("W", "S")])
                            ),
                        () => Mock.Set(editor, deepest.Entries[0], "Title", "b"),
                        () => editor.Duplicate(deepest.Entries[0]),
                        () =>
                            editor.Move(
                                Mock.Entry(editor, database.Root.Group, ("Title", "a", false)),
                                deepest
                            ),
                    ]
            )
            {
                try
                {
                    edit();
                }
                catch (EditException e)
                {
                    Assert.Equal(EditError.TooDeep, e.Error);
                    refused++;
                }
                catch (ArgumentOutOfRangeException)
                {
                    // The entry an edit before this one could not add.
                }
                using var again = Saved.Reopened(database);
                Assert.Empty(ModelComparison.Differences(database, again));
            }
        }
        Assert.Equal(expected, refused);
    }

    /// <summary>Unknown elements can be as deep as the document, and an entry takes them along.</summary>
    [Fact]
    public void An_entry_with_deep_content_does_not_go_too_deep()
    {
        const int Levels = 200;
        var deep = MockFile.Entry(
            string.Concat(Enumerable.Repeat("<Mock>", Levels))
                + string.Concat(Enumerable.Repeat("</Mock>", Levels))
        );
        using var database = Nested(100, "", deep);
        var editor = Mock.Editor(database);
        var group = database.Root.Group;
        while (group.Groups.Count > 0)
        {
            group = group.Groups[0];
        }
        var entry = database.Root.Group.Entries[0];

        Refused(EditError.TooDeep, () => editor.Move(entry, group));
        Refused(EditError.TooDeep, () => editor.Move(database.Root.Group.Groups[1], group));
        Assert.Same(entry, Assert.Single(database.Root.Group.Entries));
        using var again = Saved.Reopened(database);
    }

    /// <summary>Groups inside each other, and an entry and a group with it in the root group.</summary>
    private static KdbxDatabase Nested(int levels, string inGroup, string inRoot = "")
    {
        const string Id = "<UUID>AgAAAAAAAAAAAAAAAAAAAA==</UUID>";
        return MockDocument.Open(
            MockFile.Version4(
                MockFile.Wrap(
                    string.Concat(Enumerable.Repeat($"<Group>{Id}{inGroup}", levels - 1))
                        + string.Concat(Enumerable.Repeat("</Group>", levels - 1))
                        + inRoot
                        + (inRoot.Length > 0 ? $"<Group>{Id}{inRoot}</Group>" : "")
                )
            )
        );
    }

    /// <summary>A draft kept after the edit would change the entry behind the editor.</summary>
    [Fact]
    public void A_draft_ends_with_its_edit()
    {
        EntryDraft? added = null;
        EntryDraft? changed = null;
        EntryDraft? failed = null;
        GroupDraft? group = null;
        var entry = Editor.AddEntry(Root, draft => added = draft);
        Editor.Change(entry, draft => (changed = draft).Icon = 9);
        Editor.Change(Root, draft => (group = draft).Icon = 9);
        Assert.Throws<FormatException>(() => Editor.Change(entry, draft =>
            {
                failed = draft;
                throw new FormatException();
            }));

        foreach (var draft in (EntryDraft[])[added!, changed!, failed!])
        {
            Assert.All(
                (Action[])
                    [
                        () => draft.Tags = "late",
                        () => draft.Icon = 1,
                        () => draft.Expiry = null,
                        () => draft.AutoTypeEnabled = true,
                        () => draft.CustomIcon = null,
                        () => Mock.Set(draft, "Title", "late"),
                        () => draft.RemoveField("Title"),
                        () => draft.RemoveAttachment("a"),
                        () => draft.RenameField("Title", "a"),
                        () => draft.SetAutoTypeWindows([]),
                        () => _ = draft.Tags,
                    ],
                late => Assert.Throws<InvalidOperationException>(late)
            );
        }
        Assert.Throws<InvalidOperationException>(() => group!.Name = "late");
        Assert.Throws<InvalidOperationException>(() => _ = group!.Expiry);
        Assert.Equal((null, 9, "Root"), (entry.Tags, entry.Icon, Root.Name));
        Assert.Single(entry.History!.Items);
    }
}
