using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// An item that is in the same group in both versions, but was moved there at another time or from another
/// group: the later move is taken over, and the plan names it as what it is.
/// </summary>
public sealed class MergeMovedAgainTests : RescueTest
{
    /// <summary>A device has the content of a rescue without its time, as after a merge by another client.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_device_that_lacks_the_time_of_a_rescue_gets_it(bool isGroup, bool isTurned)
    {
        var (old, now) = Rescued(isGroup);
        var second = Open(now.Database);
        SetLastMove(second, isGroup, Hour(0), null);
        using (var plan = Plan(second.Database, now.Database))
        {
            var item = Assert.Single(plan.Items);
            Assert.Equal((MergeKind.MovedAgain, isGroup), (item.Kind, item.IsGroup));
            Assert.Equal((MergeSide.Other, true), (item.Source, item.ChangesDatabase));
            Assert.Equal((Hour(0), Hour(5).AddSeconds(1)), (item.OpenTime, item.OtherTime));
            Assert.Equal(item.OpenPlace, item.NewPlace);
            Assert.True(plan.ChangesDatabase);
        }
        using (var plan = Plan(now.Database, second.Database))
        {
            var item = Assert.Single(plan.Items);
            Assert.Equal((MergeKind.MovedAgain, false), (item.Kind, item.ChangesDatabase));
        }

        second = Joined(second, now, isTurned);

        Assert.Equal(LastMove(now, isGroup), LastMove(second, isGroup));
        using (var plan = Plan(second.Database, now.Database))
        {
            Assert.True(plan.IsEmpty, Describe(plan));
        }
        second = Joined(second, old, isTurned);
        Assert.Equal(Home(isGroup), Parent(second, isGroup).Name);
    }

    /// <summary>The place before alone differs. A fixed order decides, so that merging again changes nothing.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Of_two_places_before_the_same_one_stays_in_every_merge(bool isGroup, bool isTurned)
    {
        At(1);
        Editor.Recycle(Two, "Bin");
        var (one, two) = Both();
        SetLastMove(one, isGroup, Hour(1), Base.Meta.RecycleBin);
        SetLastMove(two, isGroup, Hour(1), Inner.Id);
        var expected = new[] { Base.Meta.RecycleBin, Inner.Id }.Max();

        var result = Joined(one, two, isTurned);

        Assert.Equal((Hour(1), expected), LastMove(result, isGroup));
    }

    /// <summary>KeePass drops the group before when it saves, which is no change of the user.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_missing_place_before_is_no_change(bool isEmpty)
    {
        var (open, other) = Both();
        SetLastMove(open, isGroup: false, Hour(1), Two.Id);
        SetLastMove(other, isGroup: false, Hour(1), isEmpty ? Guid.Empty : null);

        Assert.True(Plan(open.Database, other.Database).IsEmpty);
        Assert.True(Plan(other.Database, open.Database).IsEmpty);
    }

    /// <summary>Four devices with four times merge in turn with one file, and stop.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Devices_with_different_times_come_to_rest(bool isGroup)
    {
        Side[] devices = [Open(), Open(), Open(), Open()];
        for (var i = 0; i < devices.Length; i++)
        {
            SetLastMove(devices[i], isGroup, Hour(i == 3 ? 2 : i), i == 0 ? null : Two.Id);
        }
        SetLastMove(devices[3], isGroup, Hour(2), Inner.Id);
        var file = Open();
        for (var turn = 0; turn < 2 * devices.Length; turn++)
        {
            devices[turn % 4] = Joined(devices[turn % 4], file);
            file = Open(devices[turn % 4].Database);
        }

        foreach (var device in devices)
        {
            using var plan = Plan(device.Database, file.Database);
            Assert.True(plan.IsEmpty, Describe(plan));
            Assert.Equal(Hour(2), LastMove(device, isGroup).Time);
        }
    }

    /// <summary>
    /// The versions have root groups with other UUIDs, and the item was in the root group before in both.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_root_group_before_is_the_same_whatever_its_uuid(bool isGroup)
    {
        var (open, other) = Both();
        SetLastMove(open, isGroup, Hour(1), open.Root.Id);
        other.Root.Id = Guid.NewGuid();
        SetLastMove(other, isGroup, Hour(1), other.Root.Id);

        using var plan = Plan(open.Database, other.Database);

        Assert.DoesNotContain(plan.Items, item => item.Kind == MergeKind.MovedAgain);
    }

    /// <summary>
    /// One threw it away and later the other did; a move on a third device was in between. The first gets the
    /// later throw, although it had the item in the bin already.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_later_of_two_throws_counts_on_every_device(bool isGroup)
    {
        Editor.Recycle(Mock.Entry(Editor, Base.Root.Group), "Bin");
        var (first, second) = Both();
        var third = Open();
        Recycle(first, isGroup, 20);
        Move(third, isGroup, 40);
        Recycle(second, isGroup, 60);

        first = Joined(first, second);
        first = Joined(first, third);

        Assert.Equal("Bin", Parent(first, isGroup).Name);
    }

    /// <summary>
    /// A clock far ahead dated a restore, or a move. The files look as if it came after a throw in between, until
    /// that time has passed.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_restore_dated_far_ahead_wins_until_that_time(bool isGroup)
    {
        Recycle(new Side(Base, Editor), isGroup, 1);
        var (first, second) = Both();
        At(900);
        if (isGroup)
        {
            first.Editor.Restore(first.Group(One));
        }
        else
        {
            first.Editor.Restore(first.Entry(Entry));
        }
        second = Joined(second, first);

        Recycle(second, isGroup, 20);
        Assert.Equal(Home(isGroup), Parent(Joined(first, second), isGroup).Name);

        At(30);
        second = Joined(second, first);
        Recycle(second, isGroup, 901);
        Assert.Equal("Bin", Parent(Joined(first, second), isGroup).Name);
    }
}
