using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// An item that a merge kept outside of the bin stays there when the same old copy is merged again, and what
/// the user throws away afterwards goes into the bin. No history is kept, so that nothing else shows why.
/// </summary>
public sealed class MergeRescueTests : RescueTest
{
    /// <summary>What happens to the database between two merges of the old copy.</summary>
    public enum Between
    {
        Nothing,
        Edits,
        EmptiesBin,
        DeletesBin,
        ReplacesBin,
    }

    public static TheoryData<bool, bool, int, Between> Cases
    {
        get
        {
            var data = new TheoryData<bool, bool, int, Between>();
            foreach (var between in Enum.GetValues<Between>())
            {
                foreach (var isGroup in (bool[])[false, true])
                {
                    data.Add(isGroup, false, 1, between);
                    data.Add(isGroup, true, 1, between);
                    data.Add(isGroup, false, 0, between);
                }
            }
            return data;
        }
    }

    /// <summary>
    /// The change that rescued it is gone, because the old copy was changed later in the bin. The old copy comes
    /// a second and a third time, on two devices.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void The_same_old_copy_again_changes_nothing(
        bool isGroup,
        bool isTurned,
        int minor,
        Between between
    )
    {
        Base.MarkSaved(Base.Header with { Minor = minor });
        var (old, now) = Rescued(isGroup, isTurned);
        At(10);
        Do(now, between);
        var second = Open(now.Database);

        for (var i = 0; i < 2; i++)
        {
            now = Joined(now, old, isTurned);
            Assert.Equal(Home(isGroup), Parent(now, isGroup).Name);
        }

        second = Joined(second, old, isTurned);
        using var plan = Plan(second.Database, now.Database);
        Assert.True(plan.IsEmpty, Describe(plan));
    }

    /// <summary>
    /// The other device has not heard of the new throw. The clock of the change that rescued it can have been
    /// ahead.
    /// </summary>
    [Theory]
    [InlineData(false, false, 6)]
    [InlineData(false, true, 6)]
    [InlineData(true, false, 6)]
    [InlineData(true, true, 6)]
    [InlineData(false, false, 900)]
    [InlineData(false, true, 900)]
    [InlineData(true, false, 900)]
    [InlineData(true, true, 900)]
    public void What_is_thrown_away_after_a_rescue_goes_into_the_bin(
        bool isGroup,
        bool isTurned,
        int rescued
    )
    {
        var (old, now) = Both();
        Recycle(old, isGroup, 5);
        Change(now, isGroup, rescued);
        now = Joined(now, old, isTurned);
        var thrown = Open(now.Database);
        Recycle(thrown, isGroup, 20);

        now = Joined(now, thrown, isTurned);

        Assert.Equal("Bin", Parent(now, isGroup).Name);
        now = Joined(now, old, isTurned);
        Assert.Equal("Bin", Parent(now, isGroup).Name);
    }

    /// <summary>A rescue and a throw in turn, each on another device: the last one counts.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_last_of_many_rescues_and_throws_counts(bool isGroup)
    {
        var (thrower, other) = Both();
        for (var hour = 10; hour < 50; hour += 10)
        {
            Recycle(thrower, isGroup, hour);
            Change(other, isGroup, hour + 2);
            other = Joined(other, thrower);
            Assert.NotEqual("Bin", Parent(other, isGroup).Name);
            thrower = Joined(thrower, other);
            Assert.NotEqual("Bin", Parent(thrower, isGroup).Name);
        }

        Recycle(thrower, isGroup, 60);
        other = Joined(other, thrower);

        Assert.Equal("Bin", Parent(other, isGroup).Name);
    }

    /// <summary>A third device moved it after the throw, and before the change that rescued it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_move_of_the_user_is_not_undone_by_a_rescue(bool isGroup)
    {
        var (old, now) = Both();
        var third = Open();
        Recycle(old, isGroup, 5);
        Move(third, isGroup, 6);
        Change(now, isGroup, 9);
        now = Joined(now, old);

        now = Joined(now, third);

        Assert.Equal("Two", Parent(now, isGroup).Name);
        now = Joined(now, old);
        Assert.Equal("Two", Parent(now, isGroup).Name);
    }

    /// <summary>
    /// The entry came out of a group in the bin, and the merge takes that group out too. Then only the old copy
    /// shows that it was a bin.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_move_out_of_a_group_in_the_bin_stays_when_that_group_comes_back(bool isTurned)
    {
        var (old, now) = Both();
        Recycle(old, isGroup: false, 5);
        At(6);
        now.Editor.Recycle(now.Group(Two), "Bin");
        now.Editor.Move(now.Entry(Entry), now.Group(Two));
        now.Editor.Move(now.Entry(Entry), now.Group(One));
        At(7);
        old.Editor.Change(old.Group(Two), draft => draft.Notes = "used");

        for (var i = 0; i < 3; i++)
        {
            now = Joined(now, old, isTurned);
            Assert.Equal(("One", "Root"), (now.Parent(Entry).Name, now.Parent(Two).Name));
        }
    }

    /// <summary>
    /// Another copy threw it away after the last change that the result has. That is a new throw, and the plan
    /// names it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_later_throw_of_another_copy_counts_and_is_named(bool isGroup)
    {
        var another = Open();
        Recycle(another, isGroup, 9);
        var (_, now) = Rescued(isGroup);

        using var plan = Plan(now.Database, another.Database);

        var id = isGroup ? One.Id : Entry.Id;
        var item = Assert.Single(plan.Items, each => each.Id == id && each.Kind == MergeKind.Moved);
        Assert.Equal((MergeSide.Other, true), (item.Source, item.ChangesDatabase));
        Assert.Equal("Bin", item.NewPlace![^1]);
    }

    /// <summary>Two old copies, each with a bin of its own, come in turn.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Two_old_copies_with_their_own_bins_come_to_rest(bool isGroup)
    {
        var (old, now) = Both();
        var another = Open();
        Recycle(old, isGroup, 5);
        Recycle(another, isGroup, 6);
        Change(now, isGroup, 7);
        now = Joined(now, old);
        now = Joined(now, another);
        Change(old, isGroup, 8);

        for (var i = 0; i < 2; i++)
        {
            now = Joined(now, old);
            now = Joined(now, another);
            Assert.Equal(Home(isGroup), Parent(now, isGroup).Name);
        }
    }

    /// <summary>One copy threw it away and another deleted it, before the change or after it.</summary>
    [Theory]
    [InlineData(false, 6, true)]
    [InlineData(true, 6, true)]
    [InlineData(false, 9, false)]
    [InlineData(true, 9, false)]
    public void A_deletion_beside_a_bin_counts_by_its_own_time(
        bool isGroup,
        int deleted,
        bool stays
    )
    {
        var (old, now) = Both();
        var another = Open();
        Recycle(old, isGroup, 5);
        At(deleted);
        if (isGroup)
        {
            another.Editor.Delete(another.Group(One));
        }
        else
        {
            another.Editor.Delete(another.Entry(Entry));
        }
        Change(now, isGroup, 7);

        for (var i = 0; i < 2; i++)
        {
            now = Joined(now, old);
            now = Joined(now, another);
            Assert.Equal(stays, isGroup ? now.Find(One) is not null : now.Find(Entry) is not null);
        }
    }

    /// <summary>What was changed in a thrown group brings the group back, and it stays.</summary>
    [Fact]
    public void A_group_that_came_back_for_its_content_stays()
    {
        var (old, now) = Both();
        Recycle(old, isGroup: true, 5);
        At(6);
        now.Set(Deep, "Notes", "6");
        At(8);
        old.Set(Deep, "Notes", "8");

        for (var i = 0; i < 3; i++)
        {
            now = Joined(now, old);
            Assert.Equal(
                ("Root", "One", "Inner"),
                (now.Parent(One).Name, now.Parent(Inner).Name, now.Parent(Deep).Name)
            );
        }
    }

    /// <summary>A client can leave out the time of the move, in either version.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Without_the_time_of_a_move_it_stays_outside(bool lacksOld, bool lacksNow)
    {
        var (old, now) = Both();
        Recycle(old, isGroup: false, 5);
        Change(now, isGroup: false, 6);
        Change(old, isGroup: false, 8);
        if (lacksOld)
        {
            old.Entry(Entry).Times!.LocationChanged = null;
        }
        if (lacksNow)
        {
            now.Entry(Entry).Times!.LocationChanged = null;
        }

        for (var i = 0; i < 3; i++)
        {
            now = Joined(now, old);
            Assert.Equal("One", now.Parent(Entry).Name);
        }

        Assert.Equal(
            lacksOld ? (lacksNow ? null : Hour(0)) : Hour(5).AddSeconds(1),
            now.Entry(Entry).Times!.LocationChanged
        );
    }

    /// <summary>The result says when it came out of which bin. Both ways to merge write the same.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 5)]
    [InlineData(false, 7)]
    [InlineData(true, 0)]
    [InlineData(true, 5)]
    [InlineData(true, 7)]
    public void The_result_was_moved_one_second_after_the_throw_or_later(bool isGroup, int moved)
    {
        var (old, now) = Both();
        Recycle(old, isGroup, 5);
        Change(now, isGroup, 6);
        if (moved > 0)
        {
            Move(now, isGroup, moved);
        }
        // A move that was made later stays as it is.
        var expected =
            moved == 7
                ? (Hour(7), LastMove(now, isGroup).Previous)
                : (Hour(5).AddSeconds(1), Parent(old, isGroup).Id);

        foreach (var isTurned in (bool[])[false, true])
        {
            var result = Joined(now, old, isTurned);
            Assert.Equal(expected, LastMove(result, isGroup));
        }
    }

    /// <summary>
    /// A change brings a group back, and the version that threw it away moved the group around it into it. The
    /// earlier move is undone, and the group is in the bin as that version has it.
    /// </summary>
    [Fact]
    public void A_group_that_goes_back_for_a_circle_has_no_rescue()
    {
        Editor.Move(One, Two);
        var (changed, thrown) = Both();
        Recycle(thrown, isGroup: true, 5);
        At(9);
        thrown.Editor.Move(thrown.Group(Two), thrown.Group(One));
        Change(changed, isGroup: true, 10);
        var expected = LastMove(thrown, isGroup: true);

        var result = Joined(changed, thrown);

        Assert.Equal(("Bin", "One"), (Parent(result, true).Name, result.Parent(Two).Name));
        Assert.Equal(expected, LastMove(result, isGroup: true));
    }

    /// <summary>
    /// A clock ahead made the entry. Its time stays, and the bin as the place before says that it was moved.
    /// </summary>
    [Fact]
    public void A_rescue_of_what_a_clock_ahead_made_stays()
    {
        Entry.Times!.Created = Entry.Times.LocationChanged = Hour(900);

        var (old, now) = Rescued(isGroup: false);

        Assert.Equal(Hour(900), LastMove(now, isGroup: false).Time);
        now = Joined(now, old);
        Assert.Equal("One", now.Parent(Entry).Name);
    }

    /// <summary>The open database has it outside already, and gets the time all the same.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_rescue_changes_the_open_database_also_in_place(bool isGroup)
    {
        var (old, now) = Both();
        Recycle(old, isGroup, 5);
        Change(now, isGroup, 6);

        using var plan = Plan(now.Database, old.Database);

        var item = Assert.Single(plan.Items, each => each.Kind == MergeKind.Moved);
        Assert.Equal((MergeSide.Open, true), (item.Source, item.ChangesDatabase));
        Assert.Equal(item.OpenPlace, item.NewPlace);
    }

    /// <summary>There is no second after the last one.</summary>
    [Fact]
    public void A_throw_at_the_end_of_time_is_no_error()
    {
        var (old, now) = Both();
        Recycle(old, isGroup: false, 5);
        old.Entry(Entry).Times!.LocationChanged = DateTime.MaxValue;
        Change(now, isGroup: false, 6);
        now.Entry(Entry).Times!.Modified = DateTime.MaxValue;

        now = Joined(now, old);

        Assert.Equal("One", now.Parent(Entry).Name);
    }

    private void Do(Side side, Between between)
    {
        var meta = side.Database.Meta;
        switch (between)
        {
            case Between.Edits:
                side.Set(Deep, "Notes", "changed");
                break;
            case Between.EmptiesBin:
                side.Editor.EmptyBin();
                break;
            case Between.DeletesBin:
                side.Editor.Delete(side.Root.Groups.Single(group => group.Id == meta.RecycleBin));
                break;
            case Between.ReplacesBin:
                var next = side.Editor.AddGroup(side.Root, "Trash");
                (meta.RecycleBin, meta.RecycleBinChanged) = (next.Id, Hour(10));
                break;
        }
    }
}
