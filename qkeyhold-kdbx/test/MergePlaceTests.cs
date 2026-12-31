using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>The rules for where entries and groups are: moves, deletions, the recycle bin and the order.</summary>
public sealed class MergePlaceTests : MergeTest
{
    private readonly KdbxEditor _editor;
    private readonly KdbxGroup _one;
    private readonly KdbxGroup _two;
    private readonly KdbxGroup _three;
    private readonly KdbxEntry _entry;

    /// <summary>Two groups in the root group, and an entry and a third group in the first.</summary>
    public MergePlaceTests()
    {
        At(0);
        _editor = Mock.Editor(Base, Clock);
        _one = _editor.AddGroup(Base.Root.Group, "One");
        _two = _editor.AddGroup(Base.Root.Group, "Two");
        _three = _editor.AddGroup(_one, "Three");
        _entry = Mock.Entry(_editor, _one, ("Title", "Mock", false), ("Notes", "base", false));
    }

    [Theory]
    [InlineData(1, 0, "Two", "Moved entry Open")]
    [InlineData(0, 1, "Three", "Moved entry Other!")]
    [InlineData(2, 1, "Two", "Moved entry Open")]
    [InlineData(1, 2, "Three", "Moved entry Other!")]
    public void The_last_move_wins(int here, int there, string expected, string items)
    {
        var (open, other) = Both();
        Move(open, _two, here);
        Move(other, _three, there);

        var plan = Merge(open, other);

        Assert.Equal(expected, open.Parent(_entry).Name);
        Assert.Equal(items, Describe(plan));
        Assert.Equal(_one.Id, open.Entry(_entry).PreviousParentGroup);
    }

    [Fact]
    public void Of_two_moves_in_the_same_second_both_ways_to_merge_take_the_same()
    {
        var (open, other) = Both();
        Move(open, _two, 1);
        Move(other, _three, 1);

        Merge(open, other);

        Assert.Contains(open.Parent(_entry).Name, (string[])["Two", "Three"]);
    }

    /// <summary>The time is missing on both sides, and the previous group tells which came last.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_times_the_one_that_came_from_there_was_moved(bool isHere)
    {
        var (open, other) = Both();
        Move(isHere ? open : other, _two, 1);
        open.Entry(_entry).Times!.LocationChanged = null;
        other.Entry(_entry).Times!.LocationChanged = null;

        Merge(open, other);

        Assert.Equal("Two", open.Parent(_entry).Name);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void A_move_and_a_change_both_count(int move, int change)
    {
        var (open, other) = Both();
        Move(open, _two, move);
        At(change);
        other.Set(_entry, "Notes", "changed");

        var plan = Merge(open, other);

        Assert.Equal("Two", open.Parent(_entry).Name);
        Assert.Equal("changed", MockContent.Field(open.Entry(_entry), "Notes").Text());
        Assert.Equal("Moved entry Open, Changed entry Other! (Notes)", Describe(plan));
    }

    [Theory]
    [InlineData(1, 2, true)]
    [InlineData(1, 1, true)]
    [InlineData(2, 1, false)]
    public void A_later_move_saves_an_entry_from_its_deletion(int delete, int move, bool stays)
    {
        var (open, other) = Both();
        At(delete);
        open.Editor.Delete(open.Entry(_entry));
        Move(other, _two, move);

        Merge(open, other);

        Assert.Equal(stays, open.Find(_entry) is not null);
    }

    /// <summary>What was deleted with the group goes, and what is new in it stays, with the group.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void New_entries_in_a_deleted_group_survive_with_it(bool isDeletedHere)
    {
        var (open, other) = Both();
        var (deleting, adding) = isDeletedHere ? (open, other) : (other, open);
        At(1);
        var added = Mock.Entry(adding.Editor, adding.Group(_three), ("Title", "New", false));
        At(2);
        deleting.Editor.Delete(deleting.Group(_one));

        var plan = Merge(open, other);

        Assert.NotNull(open.Find(_one));
        Assert.Equal("Three", open.Parent(added).Name);
        Assert.Null(open.Find(_entry));
        Assert.Equal(
            isDeletedHere
                ? "Added group Other!, Deleted entry Open, Added group Other!, Added entry Other!"
                : "Added group Open, Deleted entry Other!, Added group Open, Added entry Open",
            Describe(plan)
        );
    }

    [Theory]
    [InlineData(1, 2, true)]
    [InlineData(2, 1, false)]
    public void A_deleted_group_comes_back_with_its_entries_when_it_was_changed_later(
        int delete,
        int change,
        bool stays
    )
    {
        var (open, other) = Both();
        At(delete);
        open.Editor.Delete(open.Group(_one));
        At(change);
        other.Editor.Change(other.Group(_one), draft => draft.Name = "Renamed");

        Merge(open, other);

        Assert.Equal(stays, open.Find(_one) is not null);
        Assert.Equal(stays, open.Find(_entry) is not null);
    }

    /// <summary>An entry that left the group before it was deleted is not in it any more.</summary>
    [Fact]
    public void A_group_without_what_was_moved_out_is_deleted()
    {
        var (open, other) = Both();
        Move(other, _two, 1);
        At(2);
        other.Editor.Delete(other.Group(_one));

        Merge(open, other);

        Assert.Null(open.Find(_one));
        Assert.Equal("Two", open.Parent(_entry).Name);
    }

    [Theory]
    [InlineData(1, 2, "One")]
    [InlineData(2, 1, "Two")]
    [InlineData(1, 1, null)]
    public void Two_groups_moved_into_each_other_make_no_circle(int here, int there, string? top)
    {
        var (open, other) = Both();
        At(here);
        open.Editor.Move(open.Group(_one), open.Group(_two));
        At(there);
        other.Editor.Move(other.Group(_two), other.Group(_one));

        Merge(open, other);

        // The later move holds, so the group it went into is on top.
        Assert.Equal(top ?? open.Root.Groups[0].Name, Assert.Single(open.Root.Groups).Name);
        Assert.Equal(4, open.Root.WithGroups().Count());
    }

    [Fact]
    public void A_circle_over_three_groups_is_broken_at_its_first_move()
    {
        var four = _editor.AddGroup(Base.Root.Group, "Four");
        var (open, other) = Both();
        At(1);
        open.Editor.Move(open.Group(_one), open.Group(_two));
        At(3);
        other.Editor.Move(other.Group(_two), other.Group(four));
        At(2);
        other.Editor.Move(other.Group(four), other.Group(_one));

        Merge(open, other);

        Assert.Equal(["One"], open.Root.Groups.Select(group => group.Name));
        Assert.Equal(5, open.Root.WithGroups().Count());
    }

    [Theory]
    [InlineData(1, 2, "One")]
    [InlineData(2, 2, "One")]
    [InlineData(3, 2, "Bin")]
    public void A_change_after_the_recycle_bin_brings_an_entry_back(
        int recycle,
        int change,
        string expected
    )
    {
        var (open, other) = Both();
        At(recycle);
        open.Editor.Recycle(open.Entry(_entry), "Bin");
        At(change);
        other.Set(_entry, "Notes", "changed");

        var plan = Merge(open, other);

        Assert.Equal(expected, open.Parent(_entry).Name);
        Assert.Equal("changed", MockContent.Field(open.Entry(_entry), "Notes").Text());
        // Only this version has a bin, so the setting changes nothing here.
        var setting = Assert.Single(plan.Settings);
        Assert.Equal(
            (MergeSettingKind.RecycleBin, MergeSide.Open, false),
            (setting.Kind, setting.Source, setting.ChangesDatabase)
        );
    }

    /// <summary>The same for a group, whose content counts with it.</summary>
    [Theory]
    [InlineData(1, 2, "Root")]
    [InlineData(3, 2, "Bin")]
    public void A_change_in_a_group_after_the_recycle_bin_brings_the_group_back(
        int recycle,
        int change,
        string expected
    )
    {
        var (open, other) = Both();
        At(recycle);
        other.Editor.Recycle(other.Group(_one), "Bin");
        At(change);
        open.Set(_entry, "Notes", "changed");

        Merge(open, other);

        Assert.Equal(expected, open.Parent(_one).Name);
        Assert.Equal("One", open.Parent(_entry).Name);
    }

    /// <summary>An entry that was changed later and then left the group says nothing about the group.</summary>
    [Fact]
    public void A_group_in_the_bin_stays_there_when_what_was_changed_is_elsewhere()
    {
        var (open, other) = Both();
        At(2);
        open.Editor.Recycle(open.Group(_one), "Bin");
        At(3);
        other.Set(_entry, "Notes", "changed");
        Move(other, _two, 4);

        Merge(open, other);

        Assert.Equal("Bin", open.Parent(_one).Name);
        Assert.Equal("Two", open.Parent(_entry).Name);
    }

    /// <summary>One version moved an entry into a group and threw it away, the other changed the entry later.</summary>
    [Fact]
    public void A_later_change_saves_an_entry_that_was_moved_before_its_group_was_thrown_away()
    {
        var (open, other) = Both();
        Move(open, _two, 1);
        At(2);
        open.Editor.Recycle(open.Group(_two), "Bin");
        At(3);
        other.Set(_entry, "Notes", "changed");

        Merge(open, other);

        Assert.Equal("Two", open.Parent(_entry).Name);
        Assert.Equal("Root", open.Parent(_two).Name);
    }

    /// <summary>
    /// A bin inside a group is used after the group was thrown away. The bin goes into the newer one, so the
    /// next merge would see nothing that saves the group.
    /// </summary>
    [Fact]
    public void What_is_thrown_into_a_bin_does_not_save_the_group_around_it()
    {
        var second = Mock.Entry(_editor, Base.Root.Group, ("Title", "Second", false));
        var third = Mock.Entry(_editor, Base.Root.Group, ("Title", "Third", false));
        var (open, other) = Both();
        At(1);
        open.Editor.Recycle(open.Entry(second), "Bin A");
        At(2);
        open.Editor.Move(
            open.Root.GroupList.Single(each => each.Name == "Bin A"),
            open.Group(_one)
        );
        At(4);
        other.Editor.Recycle(other.Group(_one), "Bin B");
        At(5);
        open.Editor.Recycle(open.Entry(third), "Bin A");

        Merge(open, other);

        Assert.Equal("Bin B", open.Parent(_one).Name);
        Assert.Equal("Bin A", open.Parent(third).Name);
        Assert.Equal("Bin B", open.Parent(open.Parent(third)).Name);
    }

    /// <summary>
    /// Each side threw something away before there was a bin. One bin goes into the other, so nothing that was
    /// thrown away stands among the other entries.
    /// </summary>
    [Fact]
    public void The_second_recycle_bin_goes_into_the_first()
    {
        var second = Mock.Entry(_editor, Base.Root.Group, ("Title", "Second", false));
        var (open, other) = Both();
        At(1);
        open.Editor.Recycle(open.Entry(_entry), "Bin A");
        At(2);
        other.Editor.Recycle(other.Entry(second), "Bin B");

        Merge(open, other);

        var bin = open.Root.WithGroups().Single(group => group.Id == open.Database.Meta.RecycleBin);
        Assert.Equal("Bin B", bin.Name);
        Assert.Equal("Bin A", Assert.Single(bin.Groups).Name);
        Assert.Equal("Bin A", open.Parent(_entry).Name);
        Assert.Equal("Bin B", open.Parent(second).Name);
    }

    /// <summary>The older bin stays in the newer one, also when it is merged again with something new in it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_older_recycle_bin_does_not_come_out_again(bool isOlderHere)
    {
        var second = Mock.Entry(_editor, Base.Root.Group, ("Title", "Second", false));
        var third = Mock.Entry(_editor, Base.Root.Group, ("Title", "Third", false));
        var (open, other) = Both();
        var (older, newer) = isOlderHere ? (open, other) : (other, open);
        At(1);
        older.Editor.Recycle(older.Entry(_entry), "Bin A");
        At(2);
        newer.Editor.Recycle(newer.Entry(second), "Bin B");
        At(5);
        older.Editor.Recycle(older.Entry(third), "Bin A");

        Merge(open, other);

        Assert.Equal("Bin B", open.Parent(open.Parent(third)).Name);
    }

    /// <summary>The format has no time for the order.</summary>
    [Fact]
    public void New_entries_stand_where_they_stood_and_the_order_of_the_open_one_stays()
    {
        var b = Mock.Entry(_editor, _one, ("Title", "B", false));
        var c = Mock.Entry(_editor, _one, ("Title", "C", false));
        var (open, other) = Both();
        At(1);
        // Within the group a move changes the order only.
        open.Editor.Move(open.Entry(_entry), open.Group(_one));
        var x = Mock.Entry(other.Editor, other.Group(_one), ("Title", "X", false));
        other.Editor.Move(other.Entry(c), other.Group(_one));

        var plan = Merge(open, other);

        // There: Mock, B, X, C. Here: B, C, Mock.
        Assert.Equal(
            [b.Id, x.Id, c.Id, _entry.Id],
            open.Group(_one).Entries.Select(entry => entry.Id)
        );
        Assert.Equal("Reordered group Open, Added entry Other!", Describe(plan));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_group_and_an_entry_can_have_the_same_uuid(bool isGroupHere)
    {
        var (open, other) = Both();
        var (first, second) = isGroupHere ? (open, other) : (other, open);
        first.Editor.Delete(first.Entry(_entry));
        first.Database.Root.DeletedObjects = null;
        first.Editor.AddGroup(first.Root, "Same").Id = _entry.Id;

        Merge(open, other);

        Assert.NotNull(open.Find(_entry));
        Assert.Contains(open.Root.Groups, group => group.Id == _entry.Id);
    }

    [Fact]
    public void Another_root_group_is_the_same_place()
    {
        var second = Mock.Entry(_editor, Base.Root.Group, ("Title", "Second", false));
        var (open, other) = Both();
        var id = open.Root.Id;
        other.Root.Id = Guid.NewGuid();
        At(1);
        var added = Mock.Entry(other.Editor, other.Root, ("Title", "New", false));
        other.Editor.Move(other.Entry(second), other.Group(_two));

        var plan = Merge(open, other);

        Assert.True(plan.HasOtherRoot);
        Assert.Equal(id, open.Root.Id);
        Assert.Equal(id, open.Parent(added).Id);
        Assert.Equal(id, open.Entry(second).PreviousParentGroup);
        Assert.Equal("Added entry Other!, Moved entry Other!", Describe(plan));
    }

    private void Move(Side side, KdbxGroup target, int hour)
    {
        if (hour > 0)
        {
            At(hour);
            side.Editor.Move(side.Entry(_entry), side.Group(target));
        }
    }
}
