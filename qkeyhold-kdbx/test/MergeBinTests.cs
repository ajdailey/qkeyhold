using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Merging;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Groups in the recycle bin, groups in groups, and two bins.</summary>
public sealed class MergeBinTests : MergeTest
{
    private readonly KdbxEditor _editor;
    private readonly KdbxGroup _outer;
    private readonly KdbxGroup _inner;
    private readonly KdbxEntry _entry;

    public MergeBinTests()
    {
        At(0);
        _editor = Mock.Editor(Base, Clock);
        _outer = _editor.AddGroup(Base.Root.Group, "Outer");
        _inner = _editor.AddGroup(_outer, "Inner");
        _entry = Mock.Entry(_editor, _inner, ("Title", "Mock", false));
    }

    /// <summary>Nobody can tell which came first, and outside of the bin the user sees it.</summary>
    [Fact]
    public void A_change_in_the_same_second_brings_a_group_back()
    {
        var (open, other) = Both();
        At(2);
        open.Editor.Recycle(open.Group(_outer), "Bin");
        other.Set(_entry, "Notes", "changed");

        Merge(open, other);

        Assert.Equal("Root", open.Parent(_outer).Name);
    }

    /// <summary>
    /// Both groups were thrown away one by one. Only the inner one was changed later, and what is in it comes
    /// back with the group around it, because it goes back there.
    /// </summary>
    [Theory]
    [InlineData(5, "Root", "Outer")]
    [InlineData(0, "Bin", "Bin")]
    public void The_innermost_group_is_decided_first(int changed, string outer, string inner)
    {
        var (open, other) = Both();
        At(2);
        open.Editor.Recycle(open.Group(_inner), "Bin");
        At(3);
        open.Editor.Recycle(open.Group(_outer), "Bin");
        if (changed > 0)
        {
            At(changed);
            other.Set(_entry, "Notes", "changed");
        }

        Merge(open, other);

        Assert.Equal(outer, open.Parent(_outer).Name);
        Assert.Equal(inner, open.Parent(_inner).Name);
    }

    /// <summary>What was changed later and then deleted, with its group or alone, saves no group.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_is_deleted_does_not_bring_a_group_back(bool withGroup)
    {
        var (open, other) = Both();
        At(5);
        other.Set(_entry, "Notes", "changed");
        other.Editor.Change(other.Group(_inner), draft => draft.Name = "Renamed");
        At(2);
        open.Editor.Recycle(open.Group(_outer), "Bin");
        At(6);
        if (withGroup)
        {
            open.Editor.Delete(open.Group(_inner));
        }
        else
        {
            open.Editor.Delete(open.Entry(_entry));
            open.Group(_inner).Name = "Renamed";
            open.Group(_inner).Times!.Modified = Hour(5);
        }

        Merge(open, other);

        Assert.Equal("Bin", open.Parent(_outer).Name);
        Assert.Null(open.Find(_entry));
        Assert.Equal(!withGroup, open.Find(_inner) is not null);
    }

    /// <summary>A group that left before is not in it any more, so its later change does not count.</summary>
    [Fact]
    public void A_group_that_was_moved_out_does_not_bring_the_old_one_back()
    {
        var (open, other) = Both();
        At(1);
        open.Editor.Move(open.Group(_inner), open.Root);
        At(2);
        open.Editor.Recycle(open.Group(_outer), "Bin");
        At(5);
        other.Set(_entry, "Notes", "changed");

        Merge(open, other);

        Assert.Equal("Bin", open.Parent(_outer).Name);
        Assert.Equal("Root", open.Parent(_inner).Name);
    }

    /// <summary>One version uses another group as its bin now, and the old one is a group like others there.</summary>
    [Fact]
    public void A_group_that_was_the_bin_stays_where_it_is()
    {
        var old = _editor.AddGroup(Base.Root.Group, "Old bin");
        Base.Meta.RecycleBin = old.Id;
        var (open, other) = Both();
        At(1);
        var bin = open.Editor.AddGroup(open.Root, "New bin");
        (open.Database.Meta.RecycleBin, open.Database.Meta.RecycleBinChanged) = (bin.Id, Hour(1));

        Merge(open, other);

        Assert.Equal(bin.Id, open.Database.Meta.RecycleBin);
        Assert.Equal("Root", open.Parent(old).Name);
    }

    /// <summary>The newer bin is inside the older one, which cannot go into it.</summary>
    [Fact]
    public void A_bin_around_the_other_one_stays_outside()
    {
        var (open, other) = Both();
        var older = other.Editor.AddGroup(other.Root, "Older");
        older.Id = _outer.Id;
        other.Root.GroupList.RemoveAll(group => group.Id == _outer.Id && group != older);
        (other.Database.Meta.RecycleBin, other.Database.Meta.RecycleBinChanged) = (
            older.Id,
            Hour(1)
        );
        open.Root.GroupList.Clear();
        At(2);
        var newer = open.Editor.AddGroup(open.Root, "Newer");
        // The other version has the newer bin too, in the older one.
        other.Editor.AddGroup(older, "Newer").Id = newer.Id;
        At(3);
        other.Editor.Move(other.Group(newer), other.Root);
        other.Editor.Move(other.Group(newer), other.Group(older));
        (open.Database.Meta.RecycleBin, open.Database.Meta.RecycleBinChanged) = (newer.Id, Hour(2));

        Merge(open, other);

        Assert.Equal(older.Id, open.Parent(newer).Id);
        Assert.Equal("Root", open.Parent(older).Name);
    }

    /// <summary>The older bin came from its place when the newer was made, so later merges leave it there.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_older_bin_knows_when_and_from_where_it_moved(bool lacksTimes)
    {
        var second = Mock.Entry(_editor, Base.Root.Group, ("Title", "Second", false));
        var (open, other) = Both();
        At(1);
        open.Editor.Recycle(open.Entry(_entry), "Bin A");
        At(4);
        other.Editor.Recycle(other.Entry(second), "Bin B");
        if (lacksTimes)
        {
            open.Parent(_entry).Times = null;
        }

        Merge(open, other);

        var older = open.Parent(_entry);
        Assert.Equal("Bin A", older.Name);
        Assert.Equal(
            (Hour(4), open.Root.Id),
            (older.Times!.LocationChanged, older.PreviousParentGroup)
        );
    }

    /// <summary>
    /// The version with the older bin was not merged yet, and used that bin after the merge: it stays in the
    /// newer one all the same.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void A_nested_bin_stays_when_it_is_used_later(bool isOlderOpen, bool isMoved)
    {
        var second = Mock.Entry(_editor, Base.Root.Group, ("Title", "Second", false));
        var third = Mock.Entry(_editor, Base.Root.Group, ("Title", "Third", false));
        var (older, newer) = Both();
        At(1);
        older.Editor.Recycle(older.Entry(_entry), "Bin A");
        At(4);
        newer.Editor.Recycle(newer.Entry(second), "Bin B");
        Merge(newer, Open(older.Database));
        At(6);
        older.Editor.Recycle(older.Entry(third), "Bin A");
        var bin = older.Parent(third);
        if (isMoved)
        {
            bin.Times!.LocationChanged = Hour(6);
        }
        older.Editor.Change(bin, draft => draft.Notes = "used");

        var (open, other) = isOlderOpen ? (older, newer) : (newer, older);
        Merge(open, other);

        Assert.Equal(("Bin A", "Bin B"), (open.Parent(third).Name, open.Parent(bin).Name));
    }

    /// <summary>
    /// The group that was moved first is in a second circle at its other place. It must not go back to the
    /// first one.
    /// </summary>
    [Fact]
    public void A_group_leaves_a_circle_once()
    {
        var root = Base.Root.Group;
        KdbxGroup[] groups =
        [
            .. Enumerable.Range(0, 3).Select(i => _editor.AddGroup(root, $"{i}")),
        ];
        var (open, other) = Both();
        Move(open, 5, 0, 1);
        Move(other, 1, 0, 2);
        Move(other, 6, 1, 0);
        Move(open, 7, 2, 0);

        Merge(open, other);

        Assert.Equal(
            ("2", "0", "Root"),
            (open.Parent(groups[0]).Name, open.Parent(groups[1]).Name, open.Parent(groups[2]).Name)
        );

        void Move(Side side, int hour, int group, int into)
        {
            At(hour);
            side.Editor.Move(side.Group(groups[group]), side.Group(groups[into]));
        }
    }

    /// <summary>
    /// Two devices made a bin each, and a merge put the older one into the newer. A later change on a third
    /// device brings back what lies in the older one too.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_later_change_brings_back_what_is_in_the_older_of_two_bins(
        bool isGroup,
        bool isTurned
    )
    {
        At(0);
        var editor = Mock.Editor(Base, Clock);
        var group = editor.AddGroup(Base.Root.Group, "Thrown");
        var entry = Mock.Entry(editor, Base.Root.Group, ("Title", "Mock", false));
        var another = Mock.Entry(editor, Base.Root.Group);
        var (one, two) = Both();
        var third = Open();
        At(2);
        if (isGroup)
        {
            one.Editor.Recycle(one.Group(group), "Older");
        }
        else
        {
            one.Editor.Recycle(one.Entry(entry), "Older");
        }
        At(3);
        two.Editor.Recycle(two.Entry(another), "Newer");
        Merge(one, two);
        Assert.Equal("Older", (isGroup ? one.Parent(group) : one.Parent(entry)).Name);
        At(4);
        if (isGroup)
        {
            third.Editor.Change(third.Group(group), draft => draft.Notes = "changed");
        }
        else
        {
            third.Set(entry, "Notes", "changed");
        }
        var (open, other) = isTurned ? (third, Open(one.Database)) : (Open(one.Database), third);

        Merge(open, other);

        Assert.Equal("Root", (isGroup ? open.Parent(group) : open.Parent(entry)).Name);
    }

    /// <summary>
    /// The version that threw it away has named another group as its bin since. The one before is an ordinary
    /// group there, and the bin of the version with the later change.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_later_change_brings_back_what_is_in_a_bin_that_was_replaced(bool isTurned)
    {
        At(0);
        var editor = Mock.Editor(Base, Clock);
        var entry = Mock.Entry(editor, Base.Root.Group, ("Title", "Mock", false));
        editor.Recycle(Mock.Entry(editor, Base.Root.Group), "Bin");
        var (thrown, changed) = Both();
        At(2);
        thrown.Editor.Recycle(thrown.Entry(entry), "Bin");
        At(3);
        var next = thrown.Editor.AddGroup(thrown.Root, "Next");
        (thrown.Database.Meta.RecycleBin, thrown.Database.Meta.RecycleBinChanged) = (
            next.Id,
            Hour(3)
        );
        At(4);
        changed.Set(entry, "Notes", "changed");
        var (open, other) = isTurned ? (changed, thrown) : (thrown, changed);

        Merge(open, other);

        Assert.Equal("Root", open.Parent(entry).Name);
        Assert.Equal(next.Id, open.Database.Meta.RecycleBin);
    }

    /// <summary>
    /// Both made a bin at the same time, and one switched it off. The other one is the bin, whichever has the
    /// lower UUID.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Of_two_bins_as_new_the_one_in_use_stays(bool isLower)
    {
        var (open, other) = Both();
        At(1);
        var (unused, used) = (Add(open, isLower ? 1 : 3), Add(other, 2));
        open.Database.Meta.RecycleBinEnabled = false;

        Merge(open, other);

        var meta = open.Database.Meta;
        Assert.Equal((used, true), (meta.RecycleBin, meta.RecycleBinEnabled));
        Assert.Contains(open.Root.WithGroups(), group => group.Id == unused);

        static Guid Add(Side side, int number)
        {
            var bin = side.Editor.AddGroup(side.Root, $"Bin {number}");
            bin.Id = new Guid(number, 0, 0, new byte[8]);
            var meta = side.Database.Meta;
            (meta.RecycleBin, meta.RecycleBinChanged) = (bin.Id, Hour(1));
            meta.RecycleBinEnabled = true;
            return bin.Id.Value;
        }
    }

    /// <summary>
    /// The groups of both versions together can make a chain that is deeper than any file may be. The search
    /// for circles ends there, or it would walk the whole chain again for each circle.
    /// </summary>
    [Fact]
    public void A_chain_deeper_than_the_limit_ends_the_search_for_circles()
    {
        var (open, other) = Both();
        using var digest = new ContentDigest(Cancel);
        var (rootId, ids) = (open.Root.Id!.Value, new IdComparer());

        Assert.NotNull(Places(1).Merge());
        var refused = Assert.Throws<MergeRefusedException>(() => Places(0).Merge());
        Assert.Equal(MergeRefusal.TooLarge, refused.Reason);

        PlaceMerger Places(int mostDepth)
        {
            var one = new SideIndex(open.Database, rootId, ids, Cancel);
            var two = new SideIndex(other.Database, rootId, ids, Cancel);
            var moves = new LastMoves(one, two, Cancel);
            var actions = new ActionTimes(digest, moves);
            return new(one, two, MergeSide.Open, moves, actions, mostDepth, Cancel);
        }
    }

    /// <summary>One that both have in the same group cannot leave the circle, and keeps its later time.</summary>
    [Fact]
    public void A_group_with_one_place_does_not_leave_a_circle()
    {
        var target = _editor.AddGroup(Base.Root.Group, "Target");
        var (open, other) = Both();
        open.Group(_inner).Times!.LocationChanged = Hour(1);
        At(3);
        open.Editor.Move(open.Group(_outer), open.Group(target));
        At(4);
        other.Editor.Move(other.Group(target), other.Group(_inner));

        Merge(open, other);

        Assert.Equal("Inner", open.Parent(target).Name);
        Assert.Equal("Root", open.Parent(_outer).Name);
        Assert.Equal(Hour(1), open.Group(_inner).Times!.LocationChanged);
    }

    /// <summary>
    /// Two circles share a group: undoing the first move of one must not undo the same group again for the
    /// other.
    /// </summary>
    [Fact]
    public void Two_circles_end_with_every_group_below_the_root()
    {
        KdbxGroup[] groups =
        [
            .. Enumerable.Range(0, 6).Select(i => _editor.AddGroup(Base.Root.Group, $"{i}")),
        ];
        var (open, other) = Both();
        for (var i = 0; i < groups.Length; i++)
        {
            At(1 + (i % 3));
            var next = groups[(i + 1) % groups.Length];
            (i % 2 == 0 ? open : other).Editor.Move(
                (i % 2 == 0 ? open : other).Group(groups[i]),
                (i % 2 == 0 ? open : other).Group(next)
            );
        }

        Merge(open, other);

        Assert.Equal(9, open.Root.WithGroups().Count());
    }

    /// <summary>The user sees the tree as before. The other version had it another way.</summary>
    [Fact]
    public void Open_groups_and_the_count_of_uses_are_those_of_the_user()
    {
        _outer.IsExpanded = true;
        _entry.Times!.UsageCount = 3;
        var (open, other) = Both();
        other.Group(_outer).IsExpanded = false;
        other.Entry(_entry).Times!.UsageCount = 2;
        At(1);
        other.Editor.Change(other.Group(_outer), draft => draft.Name = "Renamed");

        Merge(open, other);

        Assert.True(open.Group(_outer).IsExpanded);
        Assert.Equal(3UL, open.Entry(_entry).Times!.UsageCount);
    }

    /// <summary>A note with the UUID of the root group is a mistake of somebody.</summary>
    [Fact]
    public void The_root_group_is_never_deleted()
    {
        var (open, other) = Both();
        other.Root.Id = Guid.NewGuid();
        (open.Database.Root.DeletedObjects = new()).ItemList.Add(
            new KdbxDeletedObject { Id = other.Root.Id, DeletionTime = Hour(9) }
        );
        (other.Database.Root.DeletedObjects = new()).ItemList.Add(
            new KdbxDeletedObject { Id = open.Root.Id, DeletionTime = Hour(9) }
        );

        // Each keeps its own root group, so the notes differ by direction.
        var plan = Merge(open, other, isSymmetric: false);

        Assert.DoesNotContain(plan.Items, item => item.Kind == MergeKind.Deleted);
        Assert.NotNull(open.Find(_entry));
    }
}
