using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// What counts as the last action on an item, when the other version deleted it or threw it away: a move of
/// a group around it does, and what both versions have does not.
/// </summary>
public sealed class MergeActionTests : MergeTest
{
    private readonly KdbxEditor _editor;
    private readonly KdbxGroup _one;
    private readonly KdbxGroup _inner;
    private readonly KdbxGroup _two;
    private readonly KdbxEntry _entry;
    private readonly KdbxEntry _deep;

    public MergeActionTests()
    {
        At(0);
        _editor = Mock.Editor(Base, Clock);
        _one = _editor.AddGroup(Base.Root.Group, "One");
        _inner = _editor.AddGroup(_one, "Inner");
        _two = _editor.AddGroup(Base.Root.Group, "Two");
        _entry = Mock.Entry(_editor, _one, ("Title", "Mock", false));
        _deep = Mock.Entry(_editor, _inner, ("Title", "Deep", false));
    }

    /// <summary>The user emptied the bin on one computer and restored the group on the other.</summary>
    [Theory]
    [InlineData(5, 6, true)]
    [InlineData(6, 6, true)]
    [InlineData(7, 6, false)]
    public void A_group_restored_after_the_bin_was_emptied_comes_back_with_its_content(
        int emptied,
        int restored,
        bool stays
    )
    {
        At(1);
        _editor.Recycle(_one, "Bin");
        var (open, other) = Both();
        At(emptied);
        open.Editor.EmptyBin();
        At(restored);
        other.Editor.Restore(other.Group(_one));

        Merge(open, other);

        Assert.Equal(stays, open.Find(_one) is not null);
        Assert.Equal(stays, open.Find(_inner) is not null);
        Assert.Equal(stays, open.Find(_entry) is not null);
        Assert.Equal(stays, open.Find(_deep) is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_group_moved_after_its_deletion_keeps_its_content(bool toBin)
    {
        var (open, other) = Both();
        At(5);
        open.Editor.Delete(open.Group(_one));
        At(6);
        if (toBin)
        {
            other.Editor.Recycle(other.Group(_one), "Bin");
        }
        else
        {
            other.Editor.Move(other.Group(_one), other.Group(_two));
        }

        Merge(open, other);

        Assert.Equal(toBin ? "Bin" : "Two", open.Parent(_one).Name);
        Assert.Equal("One", open.Parent(_entry).Name);
        Assert.Equal("Inner", open.Parent(_deep).Name);
    }

    /// <summary>The entry was deleted by itself, and the move of its group says nothing about it.</summary>
    [Fact]
    public void A_moved_group_does_not_bring_back_what_was_deleted_in_it()
    {
        var (open, other) = Both();
        At(5);
        open.Editor.Delete(open.Entry(_entry));
        At(6);
        other.Editor.Move(other.Group(_one), other.Group(_two));

        Merge(open, other);

        Assert.Equal("Two", open.Parent(_one).Name);
        Assert.Null(open.Find(_entry));
        Assert.NotNull(open.Find(_deep));
    }

    /// <summary>
    /// The group is new and nobody deleted it, so its move is no reason to keep what the other version deleted
    /// before.
    /// </summary>
    [Fact]
    public void A_move_of_a_new_group_does_not_bring_back_what_was_deleted_in_it()
    {
        var (open, other) = Both();
        At(2);
        var added = other.Editor.AddGroup(other.Root, "New");
        other.Editor.Move(other.Entry(_entry), added);
        At(5);
        open.Editor.Delete(open.Entry(_entry));
        At(6);
        other.Editor.Move(added, other.Group(_two));

        Merge(open, other);

        Assert.Equal("Two", open.Parent(added).Name);
        Assert.Null(open.Find(_entry));
    }

    /// <summary>Nobody knows when the entry was changed, so nobody can say that the deletion came later.</summary>
    [Fact]
    public void A_moved_group_does_not_help_to_delete_an_entry_without_times()
    {
        var (open, other) = Both();
        var times = other.Entry(_entry).Times!;
        (times.Modified, times.LocationChanged) = (null, null);
        At(5);
        open.Editor.Delete(open.Group(_one));

        Merge(open, other);

        Assert.NotNull(open.Find(_entry));
        Assert.Null(open.Find(_deep));
    }

    /// <summary>
    /// A phone whose clock was ahead changed the entry, and both computers have that version. Then one of
    /// them threw it away.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_change_that_both_have_does_not_bring_an_entry_back(bool withGroup)
    {
        At(9);
        Mock.Set(_editor, _entry, "Notes", "phone");
        var (open, other) = Both();
        At(5);
        Recycle(open, withGroup);

        Merge(open, other);

        Assert.Equal("Bin", withGroup ? open.Parent(_one).Name : open.Parent(_entry).Name);
    }

    /// <summary>The same, when the computer changed the entry before it threw it away.</summary>
    [Fact]
    public void A_change_that_is_in_the_history_does_not_bring_an_entry_back()
    {
        At(9);
        Mock.Set(_editor, _entry, "Notes", "phone");
        var (open, other) = Both();
        At(4);
        open.Set(_entry, "Notes", "here");
        At(5);
        Recycle(open, withGroup: false);

        Merge(open, other);

        Assert.Equal("Bin", open.Parent(_entry).Name);
    }

    /// <summary>What the other version did since still counts, also as an earlier version there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_change_of_the_other_version_alone_brings_it_back(bool withGroup)
    {
        At(9);
        Mock.Set(_editor, _entry, "Notes", "phone");
        var (open, other) = Both();
        At(5);
        Recycle(open, withGroup);
        At(6);
        other.Set(_entry, "Notes", "there");
        At(3);
        other.Set(_entry, "Notes", "a clock behind");

        Merge(open, other);

        Assert.Equal("One", open.Parent(_entry).Name);
        Assert.Equal("Root", open.Parent(_one).Name);
    }

    /// <summary>The other version took it out of the bin again, or renamed the group.</summary>
    [Theory]
    [InlineData(false, false, "One")]
    [InlineData(true, false, "Root")]
    [InlineData(true, true, "Root")]
    public void A_later_restore_or_name_brings_it_back(bool isGroup, bool renames, string expected)
    {
        var (open, other) = Both();
        At(5);
        Recycle(open, isGroup);
        At(6);
        if (renames)
        {
            other.Editor.Change(other.Group(_one), draft => draft.Name = "Renamed");
        }
        else
        {
            Recycle(other, isGroup);
            At(7);
            if (isGroup)
            {
                other.Editor.Restore(other.Group(_one));
            }
            else
            {
                other.Editor.Restore(other.Entry(_entry));
            }
        }

        Merge(open, other);

        Assert.Equal(expected, (isGroup ? open.Parent(_one) : open.Parent(_entry)).Name);
    }

    /// <summary>
    /// Both have the change, whose time a wrong clock gave. Another program dropped what it does not know when
    /// it saved, which is no change.
    /// </summary>
    [Fact]
    public void A_version_without_its_unknown_content_is_no_later_change()
    {
        At(9);
        Mock.Set(_editor, _entry, "Notes", "future");
        _entry.AddUnknown(new UnknownElement(0, "Mock", [], []));
        var (open, other) = Both();
        other.Entry(_entry).SetUnknown(null);
        At(2);
        Recycle(open, withGroup: false);

        Merge(open, other);

        Assert.Equal("Bin", open.Parent(_entry).Name);
    }

    /// <summary>It came out of a group in the bin, which is as good as out of the bin.</summary>
    [Fact]
    public void A_later_move_out_of_a_group_in_the_bin_brings_it_back()
    {
        At(1);
        _editor.Recycle(_two, "Bin");
        var (open, other) = Both();
        At(2);
        Recycle(open, withGroup: false);
        At(3);
        other.Editor.Move(other.Entry(_entry), other.Group(_two));
        At(4);
        other.Editor.Move(other.Entry(_entry), other.Group(_one));

        Merge(open, other);

        Assert.Equal("One", open.Parent(_entry).Name);
    }

    private void Recycle(Side side, bool withGroup)
    {
        if (withGroup)
        {
            side.Editor.Recycle(side.Group(_one), "Bin");
        }
        else
        {
            side.Editor.Recycle(side.Entry(_entry), "Bin");
        }
    }
}
