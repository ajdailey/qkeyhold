using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>A group that comes back for a later change, with what is in it.</summary>
public sealed class MergeGroupReturnTests : RescueTest
{
    /// <summary>
    /// One is changed at 10 on the first device. The second threw it away at 5, and a third emptied the bin at 8,
    /// before the change. The first merges with the second before the third, or at once with the third.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_group_changed_after_the_bin_was_emptied_keeps_its_entries(
        bool hasSecond,
        bool isTurned
    )
    {
        var (first, second) = Both();
        Recycle(second, isGroup: true, 5);
        var third = Open(second.Database);
        At(8);
        third.Editor.EmptyBin();
        Change(first, isGroup: true, 10);

        if (hasSecond)
        {
            first = Joined(first, second, isTurned);
        }
        first = Joined(first, third, isTurned);

        AssertWhole(first);
    }

    /// <summary>Two devices have the group back, and one of them changed an entry since.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_group_brought_back_on_two_devices_keeps_its_entries(bool isTurned)
    {
        var (first, second) = Both();
        var third = Open();
        Recycle(second, isGroup: true, 5);
        At(6);
        third.Editor.Delete(third.Group(One));
        Change(first, isGroup: true, 10);
        first = Joined(first, second);
        second = Joined(second, first);
        At(30);
        first.Set(Entry, "Notes", "30");

        AssertWhole(Joined(second, third, isTurned));
        AssertWhole(Joined(first, third, isTurned));
    }

    /// <summary>The change of a group around it counts too, and one before the deletion does not.</summary>
    [Theory]
    [InlineData(9, true)]
    [InlineData(7, false)]
    public void The_groups_in_it_come_back_too(int changed, bool stays)
    {
        var (first, second) = Both();
        At(8);
        second.Editor.Delete(second.Group(One));
        Change(first, isGroup: true, changed);

        first = Joined(first, second);

        Assert.Equal(
            (stays, stays, stays),
            (
                first.Find(One) is not null,
                first.Find(Inner) is not null,
                first.Find(Deep) is not null
            )
        );
    }

    /// <summary>The group was not deleted, so its change says nothing about what was deleted in it.</summary>
    [Fact]
    public void A_change_of_a_group_does_not_bring_back_one_deleted_entry()
    {
        var (first, second) = Both();
        At(8);
        second.Editor.Delete(second.Entry(Entry));
        Change(first, isGroup: true, 10);

        Assert.Null(Joined(first, second).Find(Entry));
    }

    /// <summary>
    /// A third version adds something to the group. When it meets the deletion first, the group stays, and no
    /// version says any more that it was deleted. The entry comes back only when the change meets the deletion first.
    /// </summary>
    [Fact]
    public void A_deleted_entry_comes_back_only_while_the_deletion_of_its_group_is_known()
    {
        var (deleted, changed) = Both();
        var adds = Open();
        At(8);
        deleted.Editor.Delete(deleted.Group(One));
        adds.Editor.AddGroup(adds.Group(One), "New");
        Change(changed, isGroup: true, 10);

        Assert.Null(Joined(Joined(deleted, adds), changed).Find(Entry));
        Assert.NotNull(Joined(Joined(deleted, changed), adds).Find(Entry));
        Assert.NotNull(Joined(Joined(changed, adds), deleted).Find(Entry));
    }

    /// <summary>
    /// One device moved Two into One and threw One away. The other had moved One into Two before, and changed One or
    /// what is in it afterwards: the move of Two is undone, not that of One.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_circle_takes_no_later_change_into_the_bin(bool isContent, bool isTurned)
    {
        var (changed, thrown) = Both();
        At(4);
        thrown.Editor.Move(thrown.Group(Two), thrown.Group(One));
        Recycle(thrown, isGroup: true, 5);
        Move(changed, isGroup: true, 3);
        At(10);
        if (isContent)
        {
            changed.Set(Entry, "Notes", "10");
        }
        else
        {
            Change(changed, isGroup: true, 10);
        }

        for (var i = 0; i < 2; i++)
        {
            changed = Joined(changed, thrown, isTurned);
            Assert.Equal(("Two", "Root"), (changed.Parent(One).Name, changed.Parent(Two).Name));
        }
    }

    /// <summary>
    /// The first circle is One and Two, and the move of Two is undone. That makes a second one of Two and Three, where
    /// only Three is left to be undone: it goes into the bin, as the version that threw it away has it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_group_undone_for_a_circle_has_no_rescue(bool isTurned)
    {
        var three = Editor.AddGroup(Base.Root.Group, "Three");
        var (thrown, changed) = Both();
        At(2);
        changed.Editor.Move(changed.Group(three), changed.Group(Two));
        At(3);
        thrown.Editor.Move(thrown.Group(Two), thrown.Group(three));
        At(4);
        changed.Editor.Move(changed.Group(Two), changed.Group(One));
        At(5);
        thrown.Editor.Recycle(thrown.Group(three), "Bin");
        Move(thrown, isGroup: true, 6);
        At(20);
        changed.Editor.Change(changed.Group(three), draft => draft.Notes = "20");

        var result = Joined(changed, thrown, isTurned);

        Assert.Equal(
            ("Bin", "Three", "Two"),
            (result.Parent(three).Name, result.Parent(Two).Name, result.Parent(One).Name)
        );
        Assert.Equal(Hour(5), result.Group(three).Times!.LocationChanged);
    }

    private void AssertWhole(Side side)
    {
        Assert.Equal(
            ("Root", "One", "One", "Inner"),
            (
                side.Parent(One).Name,
                side.Parent(Entry).Name,
                side.Parent(Inner).Name,
                side.Parent(Deep).Name
            )
        );
    }
}
