using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What is deleted, for good or not.</summary>
public sealed class RecycleBinTests : EditTest
{
    [Fact]
    public void Deleted_items_go_to_the_bin_and_back()
    {
        var group = Editor.AddGroup(Root, "g");
        var entry = Mock.Entry(Editor, group, ("Title", "a", false));

        Assert.True(Editor.Recycle(entry, "Bin"));

        var bin = Root.Groups[1];
        Assert.Equal(("Bin", 43), (bin.Name, bin.Icon));
        Assert.Equal((bin.Id, true), (Database.Meta.RecycleBin, Database.Meta.RecycleBinEnabled));
        Assert.Equal(
            (KdbxInherited.No, KdbxInherited.No),
            (bin.EnableAutoType, bin.EnableSearching)
        );
        Assert.Same(entry, Assert.Single(bin.Entries));
        Assert.Null(Database.Root.DeletedObjects);
        Assert.False(Editor.Recycle(entry, "Other"));
        Assert.False(Editor.Recycle(bin, "Other"));
        Assert.True(Editor.Recycle(group, "Other"));
        Assert.Same(group, Assert.Single(bin.Groups));
        Assert.False(Editor.Recycle(group, "Other"));

        // Its group is in the bin itself.
        Assert.Same(Root, Editor.Restore(entry));
        Assert.Same(Root, Editor.Restore(group));
        Editor.Move(entry, group);
        Editor.Recycle(entry, "Other");
        Assert.Same(group, Editor.Restore(entry));
        Assert.Equal((0, 0), (bin.Entries.Count, bin.Groups.Count));
    }

    [Fact]
    public void The_group_around_the_bin_does_not_go_into_it()
    {
        var group = Editor.AddGroup(Root, "g");
        Editor.Recycle(Entry("a"), "Bin");
        var bin = Root.Groups[1];
        Editor.Move(bin, group);

        Refused(EditError.InsideItself, () => Editor.Recycle(group, "Bin"));
        Assert.Same(group, Assert.Single(Root.Groups));
    }

    [Fact]
    public void Without_a_bin_nothing_is_deleted_unasked()
    {
        Database.Meta.RecycleBinEnabled = false;
        var entry = Entry("a");

        Assert.False(Editor.Recycle(entry, "Bin"));

        Assert.Same(entry, Assert.Single(Root.Entries));
        Assert.Empty(Root.Groups);
    }

    [Fact]
    public void What_is_deleted_for_good_is_noted()
    {
        var group = Editor.AddGroup(Root, "g");
        var below = Editor.AddGroup(group, "below");
        var one = Mock.Entry(Editor, below, ("Title", "a", false));
        var two = Entry("b");
        Database.Meta.EntryTemplatesGroup = below.Id;
        Later();

        Editor.Delete(two);
        Editor.Delete(group);

        Assert.Equal((0, 0), (Root.Entries.Count, Root.Groups.Count));
        Assert.Equal(
            (Guid?[])[two.Id, group.Id, below.Id, one.Id],
            Database.Root.DeletedObjects!.Items.Select(each => each.Id)
        );
        Assert.All(Database.Root.DeletedObjects.Items, each =>
            Assert.Equal(Clock.Seconds, each.DeletionTime)
        );
        Assert.Equal(Guid.Empty, Database.Meta.EntryTemplatesGroup);
        Refused(EditError.NotFound, () => Editor.Delete(two));
        Refused(EditError.NotFound, () => Editor.Change(two, _ => { }));
    }

    [Fact]
    public void The_bin_is_emptied_and_deleted()
    {
        Assert.False(Editor.EmptyBin());
        var group = Editor.AddGroup(Root, "g");
        Mock.Entry(Editor, group, ("Title", "a", false));
        Editor.Recycle(Entry("b"), "Bin");
        Editor.Recycle(group, "Bin");
        var bin = Assert.Single(Root.Groups);

        Assert.True(Editor.EmptyBin());

        Assert.Equal((0, 0), (bin.Entries.Count, bin.Groups.Count));
        Assert.Equal(3, Database.Root.DeletedObjects!.Items.Count);
        Assert.False(Editor.EmptyBin());
        Editor.Delete(bin);
        Assert.Equal(Guid.Empty, Database.Meta.RecycleBin);
        // The next one creates another.
        Assert.True(Editor.Recycle(Entry("c"), "Bin"));
        Assert.Equal(Root.Groups[0].Id, Database.Meta.RecycleBin);
    }

    /// <summary>A file can name the root group as its bin; to empty it would delete everything.</summary>
    [Fact]
    public void The_root_group_is_never_the_bin()
    {
        var entry = Entry("a");
        var group = Editor.AddGroup(Root, "g");
        Database.Meta.RecycleBin = Root.Id;

        Assert.False(Editor.EmptyBin());
        Assert.Same(entry, Assert.Single(Root.Entries));
        Assert.True(Editor.Recycle(entry, "Bin"));
        Assert.True(Editor.Recycle(group, "Bin"));

        var bin = Assert.Single(Root.Groups);
        Assert.Equal(("Bin", bin.Id), (bin.Name, Database.Meta.RecycleBin));
        Assert.Equal((1, 1), (bin.Entries.Count, bin.Groups.Count));
        Assert.Same(Root, Editor.Restore(entry));
    }

    /// <summary>The wrong one of two groups with one identity must not be emptied.</summary>
    [Fact]
    public void An_identity_of_two_groups_names_no_bin()
    {
        var first = Editor.AddGroup(Root, "g");
        var second = Editor.AddGroup(Root, "h");
        Mock.Entry(Editor, first, ("Title", "a", false));
        second.Id = first.Id;
        Database.Meta.RecycleBin = first.Id;

        Assert.False(Editor.EmptyBin());
        Assert.True(Editor.Recycle(Entry("b"), "Bin"));
        Assert.Equal(Root.Groups[2].Id, Database.Meta.RecycleBin);
    }

    /// <summary>The root stays the group of the templates: it cannot be deleted.</summary>
    [Fact]
    public void Other_references_to_the_root_group_delete_nothing()
    {
        Database.Meta.EntryTemplatesGroup = Root.Id;
        Database.Meta.LastSelectedGroup = Root.Id;
        Editor.Recycle(Entry("a"), "Bin");
        Editor.EmptyBin();
        Editor.Delete(Root.Groups[0]);
        Assert.Equal(
            (Root.Id, Root.Id),
            (Database.Meta.EntryTemplatesGroup, Database.Meta.LastSelectedGroup)
        );
    }

    /// <summary>A bin inside the bin, and an item deep in it.</summary>
    [Fact]
    public void What_is_anywhere_in_the_bin_is_not_recycled_again()
    {
        var group = Editor.AddGroup(Root, "g");
        var below = Editor.AddGroup(group, "below");
        var entry = Mock.Entry(Editor, below, ("Title", "a", false));
        Editor.Recycle(group, "Bin");

        Assert.False(Editor.Recycle(entry, "Bin"));
        Assert.False(Editor.Recycle(below, "Bin"));
        Assert.Same(entry, Assert.Single(below.Entries));
    }
}
