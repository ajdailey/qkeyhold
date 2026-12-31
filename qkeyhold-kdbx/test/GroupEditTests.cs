using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The tree of the groups.</summary>
public sealed class GroupEditTests : EditTest
{
    [Fact]
    public void A_move_notes_where_the_item_was()
    {
        var group = Editor.AddGroup(Root, "g");
        var below = Editor.AddGroup(group, "below");
        var entry = Entry("a");
        Later();

        Editor.Move(entry, below);
        Editor.Move(below, Root);

        Assert.Empty(Root.Entries);
        Assert.Same(entry, Assert.Single(below.Entries));
        Assert.Equal([group, below], Root.Groups);
        Assert.Equal((Root.Id, group.Id), (entry.PreviousParentGroup, below.PreviousParentGroup));
        Assert.Equal(
            (Clock.Seconds, Clock.Seconds),
            (entry.Times!.LocationChanged, below.Times!.LocationChanged)
        );
        Assert.NotEqual(Clock.Seconds, entry.Times.Modified);
    }

    [Fact]
    public void A_move_that_breaks_the_tree_is_refused()
    {
        var group = Editor.AddGroup(Root, "g");
        var below = Editor.AddGroup(group, "below");
        using var other = Mock.New();
        Refused(EditError.InsideItself, () => Editor.Move(group, group));
        Refused(EditError.InsideItself, () => Editor.Move(group, below));
        Refused(EditError.RootGroup, () => Editor.Move(Root, below));
        Refused(EditError.RootGroup, () => Editor.Delete(Root));
        Refused(EditError.RootGroup, () => Editor.Recycle(Root, "Bin"));
        Refused(EditError.RootGroup, () => Editor.Duplicate(Root));
        Refused(EditError.RootGroup, () => Editor.Restore(Root));
        Refused(EditError.NotFound, () => Editor.AddGroup(other.Root.Group, "a"));
        var entry = Entry("a");
        Refused(EditError.NotFound, () => Editor.Move(entry, other.Root.Group));
        Assert.Same(entry, Assert.Single(Root.Entries));
    }

    [Fact]
    public void A_duplicate_has_an_identity_of_its_own_and_no_history()
    {
        var group = Editor.AddGroup(Root, "g");
        var entry = Mock.Entry(Editor, group, ("Title", "a", false));
        Mock.Attach(Editor, entry, "f", [1]);
        Editor.AddGroup(group, "below");
        Later();

        var copy = Editor.Duplicate(entry);
        var tree = Editor.Duplicate(group);

        Assert.Equal([entry, copy], group.Entries);
        Assert.NotEqual(entry.Id, copy.Id);
        Assert.Null(copy.History);
        Assert.Equal(Clock.Seconds, copy.Times!.Created);
        Assert.Same(entry.Attachments[0].Content, copy.Attachments[0].Content);
        Assert.Equal([group, tree], Root.Groups);
        Assert.Equal("below", Assert.Single(tree.Groups).Name);
        Guid?[] ids =
        [
            .. Root.WithGroups()
                .SelectMany(each => each.Entries.Select(below => below.Id).Prepend(each.Id)),
        ];
        Assert.Equal(ids.Length, ids.Distinct().Count());
        // The copy changes alone.
        Mock.Set(Editor, tree.Entries[0], "Title", "b");
        Assert.Equal("a", MockContent.Field(entry, "Title").Text());
    }

    [Fact]
    public void A_group_is_changed()
    {
        var group = Editor.AddGroup(Root, "g");
        var entry = Mock.Entry(Editor, group, ("Title", "a", false));
        Later();

        Assert.True(Editor.Change(group, draft =>
            {
                draft.Name = "h";
                draft.Notes = "n";
                draft.Icon = 2;
                draft.Tags = "t";
                draft.IsExpanded = false;
                draft.DefaultAutoTypeSequence = "s";
                draft.EnableAutoType = KdbxInherited.No;
                draft.EnableSearching = KdbxInherited.Yes;
                draft.Expiry = Clock.Now;
            }));

        Assert.Equal(("h", "n", 2, "t"), (group.Name, group.Notes, group.Icon, group.Tags));
        Assert.Equal(Clock.Seconds, group.Times!.Modified);
        Assert.Same(entry, Assert.Single(group.Entries));
        Refused(EditError.NotFound, () =>
            Editor.Change(group, draft => draft.CustomIcon = Guid.NewGuid())
        );
        Refused(EditError.NotFound, () =>
            Editor.Change(entry, draft => draft.CustomIcon = Guid.NewGuid())
        );
    }

    /// <summary>The group an item came from is not the one it is in.</summary>
    [Fact]
    public void A_move_within_a_group_only_changes_the_order()
    {
        var group = Editor.AddGroup(Root, "g");
        var entry = Entry("a");
        var below = Editor.AddGroup(Root, "below");
        Later();
        Editor.Move(entry, group);
        Editor.Move(below, group);
        var other = Mock.Entry(Editor, group, ("Title", "b", false));
        var beside = Editor.AddGroup(group, "beside");
        var moved = Clock.Seconds;
        Later();

        Editor.Move(entry, group);
        Editor.Move(below, group);

        Assert.Equal([other, entry], group.Entries);
        Assert.Equal([beside, below], group.Groups);
        Assert.Equal((Root.Id, Root.Id), (entry.PreviousParentGroup, below.PreviousParentGroup));
        Assert.Equal((moved, moved), (entry.Times!.LocationChanged, below.Times!.LocationChanged));
    }

    [Fact]
    public void A_restore_goes_to_no_group_the_item_is_in_or_holds()
    {
        var group = Editor.AddGroup(Root, "g");
        var below = Editor.AddGroup(group, "below");
        var entry = Mock.Entry(Editor, group, ("Title", "a", false));
        entry.PreviousParentGroup = group.Id;
        Assert.Same(group, Editor.Restore(entry));
        Assert.Equal(group.Id, entry.PreviousParentGroup);

        // The group it came from is below it now.
        Editor.Move(below, Root);
        Editor.Move(group, below);
        Editor.Move(group, Root);
        Editor.Move(below, group);
        Assert.Equal(below.Id, group.PreviousParentGroup);
        Assert.Same(Root, Editor.Restore(group));
        Assert.Equal([group], Root.Groups);
        Assert.Equal(below.Id, group.PreviousParentGroup);
        Assert.Same(Root, Editor.Restore(below));
        Assert.Equal(group.Id, below.PreviousParentGroup);
    }
}
