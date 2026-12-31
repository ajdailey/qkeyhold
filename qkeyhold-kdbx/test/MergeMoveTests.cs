using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>Which moves of an item count against a throw into the bin of the other version.</summary>
public sealed class MergeMoveTests : RescueTest
{
    /// <summary>
    /// A clock ahead made the item, and nobody moved it since. Its time is no action after the throw. Without the
    /// group before, as in KDBX 4.0, too.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_time_of_its_making_does_not_bring_an_item_back(bool withGroup)
    {
        At(9);
        var group = Editor.AddGroup(Base.Root.Group, "Phone");
        var entry = Mock.Entry(Editor, One, ("Title", "Phone", false));
        var (open, other) = Both();
        At(5);
        if (withGroup)
        {
            open.Editor.Recycle(open.Group(group), "Bin");
        }
        else
        {
            open.Editor.Recycle(open.Entry(entry), "Bin");
            open.Entry(entry).PreviousParentGroup = null;
        }

        Merge(open, other);

        Assert.Equal("Bin", withGroup ? open.Parent(group).Name : open.Parent(entry).Name);
    }

    /// <summary>
    /// Both had it in the bin. One takes it out into another group and then home, so that nothing but the time
    /// says that this was after the throw.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_way_home_through_another_group_brings_it_back(bool withGroup, bool isTurned)
    {
        At(1);
        Recycle(new Side(Base, Editor), withGroup);
        var (thrown, home) = Both();
        At(5);
        MoveOut(home.Group(Two));
        At(6);
        MoveOut(withGroup ? home.Root : home.Group(One));
        var (open, other) = isTurned ? (home, thrown) : (thrown, home);

        Merge(open, other);

        Assert.Equal(
            withGroup ? "Root" : "One",
            (withGroup ? open.Parent(One) : open.Parent(Entry)).Name
        );

        void MoveOut(KdbxGroup target)
        {
            if (withGroup)
            {
                home.Editor.Move(home.Group(One), target);
            }
            else
            {
                home.Editor.Move(home.Entry(Entry), target);
            }
        }
    }

    /// <summary>It was moved away and back in the group that the other version threw away.</summary>
    [Fact]
    public void A_later_move_within_a_thrown_group_brings_the_group_back()
    {
        var (open, other) = Both();
        At(5);
        Recycle(open, isGroup: true);
        At(6);
        other.Editor.Move(other.Entry(Entry), other.Group(Two));
        other.Editor.Move(other.Entry(Entry), other.Group(One));

        Merge(open, other);

        Assert.Equal(("Root", "One"), (open.Parent(One).Name, open.Parent(Entry).Name));
    }

    /// <summary>The same phone moved an entry into the group, and one version threw the group away.</summary>
    [Fact]
    public void A_move_of_the_content_that_both_have_does_not_bring_a_group_back()
    {
        At(9);
        Editor.Move(Deep, One);
        var (open, other) = Both();
        At(5);
        Recycle(open, isGroup: true);

        Merge(open, other);

        Assert.Equal("Bin", open.Parent(One).Name);
    }

    /// <summary>What a device does with its bin after it took something out of it.</summary>
    public enum After
    {
        Nothing,
        Renames,
        Deletes,
        DeletesWithNote,
        Replaces,
    }

    public static TheoryData<bool, bool, bool, After> Restores
    {
        get
        {
            var data = new TheoryData<bool, bool, bool, After>();
            foreach (var after in Enum.GetValues<After>())
            {
                foreach (var isGroup in (bool[])[false, true])
                {
                    foreach (var hasOneBin in (bool[])[false, true])
                    {
                        data.Add(isGroup, hasOneBin, false, after);
                        data.Add(isGroup, hasOneBin, true, after);
                    }
                }
            }
            return data;
        }
    }

    /// <summary>
    /// The bin the item came out of can be deleted, renamed or replaced since, on the device that restored it.
    /// Both had thrown it into the same bin, or each into its own.
    /// </summary>
    [Theory]
    [MemberData(nameof(Restores))]
    public void A_restore_stays_whatever_becomes_of_the_bin(
        bool isGroup,
        bool hasOneBin,
        bool isTurned,
        After after
    )
    {
        At(1);
        if (hasOneBin)
        {
            Recycle(new Side(Base, Editor), isGroup);
        }
        var (thrown, restored) = Both();
        if (!hasOneBin)
        {
            Recycle(thrown, isGroup);
            Recycle(restored, isGroup);
        }
        At(6);
        if (isGroup)
        {
            restored.Editor.Restore(restored.Group(One));
        }
        else
        {
            restored.Editor.Restore(restored.Entry(Entry));
        }
        At(7);
        var meta = restored.Database.Meta;
        var bin = restored.Root.Groups.Single(group => group.Id == meta.RecycleBin);
        switch (after)
        {
            case After.Renames:
                restored.Editor.Change(bin, draft => draft.Name = "Trash");
                break;
            case After.Deletes:
            case After.DeletesWithNote:
                restored.Editor.Delete(bin);
                if (after == After.Deletes)
                {
                    // Not every client notes it.
                    restored.Database.Root.DeletedObjects = null;
                }
                break;
            case After.Replaces:
                var next = restored.Editor.AddGroup(restored.Root, "Trash");
                (meta.RecycleBin, meta.RecycleBinChanged) = (next.Id, Hour(7));
                break;
        }
        At(8);
        thrown.Set(Deep, "Notes", "changed");
        var (open, other) = isTurned ? (restored, thrown) : (thrown, restored);

        Merge(open, other);

        Assert.Equal(
            isGroup ? "Root" : "One",
            (isGroup ? open.Parent(One) : open.Parent(Entry)).Name
        );
    }

    /// <summary>
    /// The bin of the device that restored it is a group the other version has too, but not as its bin.
    /// </summary>
    [Fact]
    public void A_restore_from_a_group_that_is_a_bin_only_there_brings_it_back()
    {
        var (open, other) = Both();
        At(5);
        Recycle(open, isGroup: false);
        var meta = other.Database.Meta;
        (meta.RecycleBin, meta.RecycleBinEnabled, meta.RecycleBinChanged) = (Two.Id, true, Hour(5));
        Recycle(other, isGroup: false);
        At(6);
        other.Editor.Restore(other.Entry(Entry));
        Assert.Equal(Two.Id, other.Entry(Entry).PreviousParentGroup);

        Merge(open, other);

        Assert.Equal("One", open.Parent(Entry).Name);
    }

    /// <summary>Nobody can tell which move was later, and outside of the bin the user sees it.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Of_two_moves_in_one_second_that_out_of_the_bin_wins(bool isGroup, bool isTurned)
    {
        var (thrown, moved) = Both();
        At(5);
        Recycle(thrown, isGroup);
        if (isGroup)
        {
            moved.Editor.Move(moved.Group(One), moved.Group(Two));
        }
        else
        {
            moved.Editor.Move(moved.Entry(Entry), moved.Group(Two));
        }
        var (open, other) = isTurned ? (moved, thrown) : (thrown, moved);

        Merge(open, other);

        Assert.Equal("Two", (isGroup ? open.Parent(One) : open.Parent(Entry)).Name);
    }

    /// <summary>
    /// Both have a group in the bin, as an older bin. A later change brings back what one of them put there.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_later_change_brings_back_what_is_in_a_group_in_the_bin(
        bool isGroup,
        bool isTurned
    )
    {
        At(1);
        Editor.Recycle(Two, "Bin");
        var (thrown, changed) = Both();
        Move(thrown, isGroup, 5);
        Change(changed, isGroup, 6);

        var result = Joined(thrown, changed, isTurned);

        Assert.Equal(Home(isGroup), Parent(result, isGroup).Name);
        Assert.Equal(Home(isGroup), Parent(Joined(result, thrown), isGroup).Name);
    }

    /// <summary>
    /// The same with a group whose UUID is the lowest or the highest, and which only one threw away, or both.
    /// </summary>
    [Theory]
    [InlineData(1, false, false)]
    [InlineData(1, true, false)]
    [InlineData(-1, false, false)]
    [InlineData(-1, true, false)]
    [InlineData(1, false, true)]
    [InlineData(1, true, true)]
    [InlineData(-1, false, true)]
    [InlineData(-1, true, true)]
    public void Of_two_moves_in_one_second_that_into_a_group_in_the_bin_loses(
        int id,
        bool isTurned,
        bool isInBoth
    )
    {
        Two.Id = new Guid(id, (short)id, 0, new byte[8]);
        At(1);
        Editor.Move(Entry, Base.Root.Group);
        if (isInBoth)
        {
            Editor.Recycle(Two, "Bin");
        }
        var (inBin, outside) = Both();
        if (!isInBoth)
        {
            At(3);
            inBin.Editor.Recycle(inBin.Group(Two), "Bin");
        }
        Move(inBin, isGroup: false, 5);
        outside.Editor.Move(outside.Entry(Entry), outside.Group(Inner));

        var (open, other) = isTurned ? (outside, inBin) : (inBin, outside);

        // Merging again can still write the second after the throw, so only the place is compared.
        for (var i = 0; i < 2; i++)
        {
            using var plan = Plan(open.Database, Keep(Saved.Reopened(other.Database)));
            Assert.Equal(MergeOutcome.Applied, plan.Apply(() => { }, Cancel));
            Assert.Equal("Inner", open.Parent(Entry).Name);
        }
    }
}
