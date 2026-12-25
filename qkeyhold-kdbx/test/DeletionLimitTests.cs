using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>A deletion while the list of deleted objects is full, here with five notes.</summary>
public sealed class DeletionLimitTests
{
    private static readonly KdbxLimits _limits = new() { Objects = 5 };

    /// <summary>Two have the same time, one has none, and the time of one is in the future.</summary>
    private static readonly string _notes =
        Note('A', "2003-01-01T00:00:00Z")
        + Note('B', null)
        + Note('C', "2001-01-01T00:00:00Z", "<Mock>c</Mock>")
        + Note('D', "2001-01-01T00:00:00Z")
        + Note('E', "2999-01-01T00:00:00Z", "<Mock a=\"1\">e<Inner/></Mock>");

    private readonly MockClock _clock = new();

    /// <summary>
    /// The oldest notes go, the others keep their order and content, and the new ones come last.
    /// </summary>
    [Theory]
    [InlineData("entry", "ACDE")]
    [InlineData("icon", "ACDE")]
    [InlineData("bin", "ADE")]
    [InlineData("group", "AE")]
    public void The_oldest_notes_make_room(string deleted, string kept)
    {
        using var database = Full();
        using var before = Full();

        Delete(Mock.Editor(database, _clock), database.Root.Group, deleted);

        var notes = database.Root.DeletedObjects!.Items;
        Assert.Equal(5, notes.Count);
        Assert.Equal(
            kept.Select(name => (Guid?)Id(name)),
            notes.Take(kept.Length).Select(note => note.Id)
        );
        Assert.All(notes.Skip(kept.Length), note =>
            Assert.Equal(_clock.Seconds, note.DeletionTime)
        );
        foreach (var note in notes.Take(kept.Length))
        {
            var old = before.Root.DeletedObjects!.Items.Single(each => each.Id == note.Id);
            Assert.Empty(ModelComparison.Differences(before, database, old, note));
        }
        Assert.Single(database.Root.DeletedObjects.UnknownElements);
        Assert.True(Saved.Fits(database, _limits));
    }

    /// <summary>A group with five entries needs six notes.</summary>
    [Fact]
    public void A_deletion_larger_than_the_list_keeps_as_many_as_fit()
    {
        using var database = Full();
        var editor = Mock.Editor(database, _clock);
        var group = editor.AddGroup(database.Root.Group, "g");
        for (var i = 0; i < 5; i++)
        {
            Mock.Entry(editor, group, ("Title", "a", false));
        }
        Guid?[] ids = [group.Id, .. group.Entries.Take(4).Select(entry => entry.Id)];

        editor.Delete(group);

        Assert.Empty(database.Root.Group.Groups);
        Assert.Equal(ids, database.Root.DeletedObjects!.Items.Select(each => each.Id));
        Assert.True(Saved.Fits(database, _limits));
    }

    /// <summary>Each deletion takes the memory of its note and gives back that of the dropped one.</summary>
    [Fact]
    public void A_full_list_takes_no_more_memory()
    {
        using var database = Full();
        var editor = Mock.Editor(database, _clock);
        for (var i = 0; i < 20; i++)
        {
            var entry = Mock.Entry(editor, database.Root.Group, ("Title", "a", false));
            var left = database.Pool.Budget.Retained;

            editor.Delete(entry);

            Assert.Equal(left, database.Pool.Budget.Retained);
        }
    }

    /// <summary>Adds and deletes one item, two in the bin, or a group with two entries.</summary>
    private static void Delete(KdbxEditor editor, KdbxGroup root, string deleted)
    {
        switch (deleted)
        {
            case "entry":
                editor.Delete(Mock.Entry(editor, root, ("Title", "a", false)));
                break;
            case "icon":
                Guid icon = default;
                editor.Change(
                    (DatabaseDraft draft) =>
                    {
                        using var image = new SecretBytes([1]);
                        icon = draft.AddIcon(image);
                    }
                );
                editor.Change((DatabaseDraft draft) => draft.RemoveIcon(icon));
                break;
            case "bin":
                editor.Recycle(Mock.Entry(editor, root, ("Title", "a", false)), "Bin");
                editor.Recycle(editor.AddGroup(root, "g"), "Bin");
                Assert.True(editor.EmptyBin());
                break;
            default:
                var group = editor.AddGroup(root, "g");
                Mock.Entry(editor, group, ("Title", "a", false));
                Mock.Entry(editor, group, ("Title", "b", false));
                editor.Delete(group);
                break;
        }
    }

    private static KdbxDatabase Full() =>
        MockDocument.Open(
            MockFile
                .Version4(
                    MockFile.Wrap("", inRoot: $"<DeletedObjects><Mock/>{_notes}</DeletedObjects>")
                )
                .Build(),
            _limits
        );

    private static string Note(char name, string? time, string unknown = "") =>
        $"<DeletedObject><UUID>{Convert.ToBase64String(Id(name).ToByteArray(bigEndian: true))}</UUID>"
        + (time is null ? "" : $"<DeletionTime>{time}</DeletionTime>")
        + $"{unknown}</DeletedObject>";

    private static Guid Id(char name) => new(name, 0, 0, new byte[8]);
}
