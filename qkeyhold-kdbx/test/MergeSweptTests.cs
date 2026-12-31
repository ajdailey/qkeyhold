using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// Another client opened its copy and dated the last move of everything anew. That is no action of its user, so
/// what a user did elsewhere holds against it.
/// </summary>
public sealed class MergeSweptTests : RescueTest
{
    /// <summary>The hour at which the client opened its copy.</summary>
    private const int Swept = 50;

    private const int LastSwept = 90;

    public enum Act
    {
        Throw,
        Delete,
        Move,
        Restore,
    }

    /// <summary>Act, entry or group, both ways to merge, version of the format, before or after the opening.</summary>
    public static MatrixTheoryData<Act, bool, bool, int, int> Acts =>
        new(Enum.GetValues<Act>(), [false, true], [false, true], [0, 1], [20, 60]);

    /// <summary>Entry or group, both ways to merge.</summary>
    public static MatrixTheoryData<bool, bool> Cases => new([false, true], [false, true]);

    [Theory]
    [MemberData(nameof(Acts))]
    public void What_a_user_did_elsewhere_holds(
        Act act,
        bool isGroup,
        bool isTurned,
        int minor,
        int hour
    )
    {
        Base.MarkSaved(Base.Header with { Minor = minor });
        if (act == Act.Restore)
        {
            At(1);
            Recycle(new Side(Base, Editor), isGroup);
        }
        var (now, copy) = Both();
        var third = Open();
        Do(now, act, isGroup, hour);
        var place = Place(now, isGroup);
        Assert.NotEqual(Place(third, isGroup), place);
        Sweep.Run(copy.Database, Hour(Swept));

        now = Joined(now, copy, isTurned);
        Assert.Equal(place, Place(now, isGroup));
        now = Joined(now, copy, isTurned);
        Assert.Equal(place, Place(now, isGroup));

        // One device never met the copy, and the client opens its old one once more.
        third = Joined(third, now, isTurned);
        Assert.Equal(place, Place(third, isGroup));
        Sweep.Run(copy.Database, Hour(LastSwept));
        now = Joined(now, copy, isTurned);
        Assert.Equal(place, Place(now, isGroup));
        Assert.Equal(place, Place(Joined(copy, third, isTurned), isGroup));
    }

    /// <summary>The copy can have been opened again since, and the other version too.</summary>
    [Theory]
    [MemberData(nameof(Acts))]
    public void What_its_user_did_holds(
        Act act,
        bool isGroup,
        bool isTurned,
        int minor,
        int otherSwept
    )
    {
        Base.MarkSaved(Base.Header with { Minor = minor });
        if (act == Act.Restore)
        {
            Recycle(new Side(Base, Editor), isGroup);
        }
        // Without this the restore cannot be told from a throw of the other version.
        Sweep.Run(Base, Hour(2));
        var (now, copy) = Both();
        if (otherSwept < Swept)
        {
            Sweep.Run(now.Database, Hour(otherSwept));
        }
        Do(copy, act, isGroup, 40);
        var place = Place(copy, isGroup);
        Sweep.Run(copy.Database, Hour(Swept));
        var old = Open(now.Database);

        now = Joined(now, copy, isTurned);

        Assert.Equal(place, Place(now, isGroup));
        now = Joined(now, old, isTurned);
        Assert.Equal(place, Place(now, isGroup));
    }

    /// <summary>A first move, with no opening before it: where the item was made it was not moved to later.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void Its_move_wins_against_the_place_where_the_item_was_made(bool isGroup, bool isTurned)
    {
        var (now, copy) = Both();
        Move(copy, isGroup, 40);
        Sweep.Run(copy.Database, Hour(Swept));
        var old = Open(now.Database);

        now = Joined(now, copy, isTurned);

        Assert.Equal("Two", Parent(now, isGroup).Name);
        // The result says it with a time of its own, which the old version does not undo.
        Assert.Equal(Hour(0).AddSeconds(1), LastMove(now, isGroup).Time);
        Assert.Equal("Two", Parent(Joined(old, now, isTurned), isGroup).Name);
    }

    /// <summary>Also where the item stays, the open database gets the time that says so.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_new_time_for_a_move_is_a_change(bool isGroup)
    {
        var (now, copy) = Both();
        Move(copy, isGroup, 40);
        Sweep.Run(copy.Database, Hour(Swept));

        var item = Assert.Single(Merge(copy, now).Items);

        Assert.Equal((MergeSide.Open, true), (item.Source, item.ChangesDatabase));
    }

    /// <summary>The time of its making lies after the opening then, and is no move all the same.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void Its_move_wins_when_a_clock_ahead_made_the_item(bool isGroup, bool isTurned)
    {
        foreach (var times in (KdbxTimes[])[One.Times!, Entry.Times!])
        {
            (times.Created, times.LocationChanged) = (Hour(900), Hour(900));
        }
        var (now, copy) = Both();
        Move(copy, isGroup, 40);
        Sweep.Run(copy.Database, Hour(Swept));

        Assert.Equal("Two", Parent(Joined(now, copy, isTurned), isGroup).Name);
    }

    /// <summary>Between two places a move with a time holds, and the plan names it without a time for the other.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void Of_two_moves_the_one_that_is_dated_holds(bool isGroup, bool isTurned)
    {
        var third = Editor.AddGroup(Base.Root.Group, "Three");
        var (now, copy) = Both();
        Move(now, isGroup, 20);
        At(40);
        MoveInto(copy, isGroup, copy.Group(third));
        Sweep.Run(copy.Database, Hour(Swept));
        var (open, other) = isTurned ? (copy, now) : (now, copy);

        var plan = Merge(open, other);

        Assert.Equal("Two", Parent(open, isGroup).Name);
        var item = Assert.Single(plan.Items);
        Assert.Equal((MergeKind.Moved, true), (item.Kind, item.ChangesDatabase));
        var (dated, swept) = isTurned
            ? (item.OtherTime, item.OpenTime)
            : (item.OpenTime, item.OtherTime);
        Assert.Equal((Hour(20), null), (dated, swept));
    }

    /// <summary>
    /// The client keeps the group before of a group. It tells of the last move unless the other one was made after
    /// the opening.
    /// </summary>
    [Theory]
    [InlineData(20, false, "Three")]
    [InlineData(20, true, "Three")]
    [InlineData(60, false, "Two")]
    [InlineData(60, true, "Two")]
    public void The_group_before_of_a_group_tells(int hour, bool isTurned, string expected)
    {
        var third = Editor.AddGroup(Base.Root.Group, "Three");
        var (now, copy) = Both();
        Move(now, isGroup: true, hour);
        Move(copy, isGroup: true, 10);
        copy.Editor.Move(copy.Group(One), copy.Group(third));
        Sweep.Run(copy.Database, Hour(Swept));

        now = Joined(now, copy, isTurned);

        Assert.Equal(expected, now.Parent(One).Name);
        if (hour > Swept)
        {
            // Nothing in the copy speaks against this move, so all of it stays.
            Assert.Equal((Hour(hour), Base.Root.Group.Id), LastMove(now, isGroup: true));
        }
    }

    /// <summary>Each version notes the place of the other: the note in the copy is of a move long ago.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_move_back_holds_against_an_old_note(bool isTurned)
    {
        var third = Editor.AddGroup(Base.Root.Group, "Three");
        Move(new Side(Base, Editor), isGroup: true, 1);
        At(2);
        Editor.Move(One, third);
        var (now, copy) = Both();
        Move(now, isGroup: true, 20);
        Sweep.Run(copy.Database, Hour(Swept));

        Assert.Equal("Two", Joined(now, copy, isTurned).Parent(One).Name);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_later_change_in_the_copy_brings_an_item_back(bool isGroup, bool isTurned)
    {
        foreach (var act in (Act[])[Act.Throw, Act.Delete])
        {
            var (now, copy) = Both();
            Do(now, act, isGroup, 20);
            Change(copy, isGroup, 30);
            Sweep.Run(copy.Database, Hour(Swept));
            var old = Open(now.Database);

            now = Joined(now, copy, isTurned);
            Assert.Equal(Home(isGroup), Place(now, isGroup));
            now = Joined(now, old, isTurned);
            Assert.Equal(Home(isGroup), Place(now, isGroup));

            Recycle(now, isGroup, 70);
            now = Joined(now, copy, isTurned);
            Assert.Equal("Bin", Place(now, isGroup));
        }
    }

    /// <summary>
    /// Nothing in the files tells a restore in the copy from a copy that never heard of the throw. The throw has a
    /// time and holds.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_restore_in_the_copy_loses_against_a_throw_with_a_time(bool isGroup, bool isTurned)
    {
        At(1);
        Recycle(new Side(Base, Editor), isGroup);
        var (now, copy) = Both();
        Do(copy, Act.Restore, isGroup, 40);
        Sweep.Run(copy.Database, Hour(Swept));

        Assert.Equal("Bin", Place(Joined(now, copy, isTurned), isGroup));
    }

    /// <summary>The time of the throw is gone, so nobody can tell. Outside of the bin it is seen.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void What_was_changed_elsewhere_stays_outside_of_the_bin_of_the_copy(
        bool isGroup,
        bool isTurned
    )
    {
        var (now, copy) = Both();
        Recycle(copy, isGroup, 40);
        Sweep.Run(copy.Database, Hour(Swept));
        Change(now, isGroup, 45);

        for (var i = 0; i < 2; i++)
        {
            now = Joined(now, copy, isTurned);
            Assert.Equal(Home(isGroup), Place(now, isGroup));
        }
    }

    /// <summary>A rescue dated by the opening would undo what others threw away before it.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_throw_before_the_opening_wins_against_that_rescue(bool isGroup, bool isTurned)
    {
        var (now, copy) = Both();
        var third = Open();
        Recycle(copy, isGroup, 40);
        Sweep.Run(copy.Database, Hour(Swept));
        Change(now, isGroup, 45);
        now = Joined(now, copy, isTurned);
        Recycle(third, isGroup, 48);

        Assert.Equal("Bin", Place(Joined(now, third, isTurned), isGroup));
    }

    /// <summary>Of a circle the move is undone whose time is not known.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_circle_is_opened_at_the_swept_move(bool isTurned)
    {
        var (now, copy) = Both();
        Move(now, isGroup: true, 20);
        At(30);
        copy.Editor.Move(copy.Group(Two), copy.Group(One));
        Sweep.Run(copy.Database, Hour(Swept));

        for (var i = 0; i < 2; i++)
        {
            now = Joined(now, copy, isTurned);
            Assert.Equal(("Two", "Root"), (now.Parent(One).Name, now.Parent(Two).Name));
        }
    }

    /// <summary>A time of the opening in the result would look like a move there, and undo a real one next.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_result_has_no_swept_time(bool isTurned)
    {
        var (now, copy) = Both();
        At(10);
        var made = Mock.Entry(copy.Editor, copy.Group(Two), ("Title", "Made there", false));
        var thrown = Mock.Entry(copy.Editor, copy.Group(Two), ("Title", "Thrown there", false));
        copy.Editor.Recycle(thrown, "Bin");
        Sweep.Run(copy.Database, Hour(Swept));
        Change(now, isGroup: false, 20);

        now = Joined(now, copy, isTurned);

        Assert.DoesNotContain(
            now.Root.WithGroups()
                .Select(group => group.Times)
                .Concat(now.Entries.Select(entry => entry.Times)),
            times => times!.LocationChanged == Hour(Swept)
        );
        Assert.Equal(Hour(10), now.Entry(made).Times!.LocationChanged);
        // In the bin it was moved, only nobody knows when.
        Assert.Equal(Hour(10).AddSeconds(1), now.Entry(thrown).Times!.LocationChanged);
    }

    /// <summary>Each has a bin of its own, and that of the copy goes into the other.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_bin_in_a_bin_has_no_swept_time(bool isTurned)
    {
        var (now, copy) = Both();
        Recycle(copy, isGroup: false, 10);
        var bin = copy.Parent(Entry);
        At(20);
        now.Editor.Recycle(now.Entry(Deep), "Newer");
        Sweep.Run(copy.Database, Hour(Swept));

        now = Joined(now, copy, isTurned);

        Assert.Equal("Newer", now.Parent(bin).Name);
        Assert.Equal(Hour(20), now.Group(bin).Times!.LocationChanged);
    }

    /// <summary>With both swept nothing better is known, and the result is a swept version again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Of_two_openings_the_result_has_the_first(bool isTurned)
    {
        var (one, two) = Both();
        Sweep.Run(one.Database, Hour(30));
        Sweep.Run(two.Database, Hour(Swept));
        Move(one, isGroup: false, 40);
        Change(two, isGroup: true, 60);
        At(35);
        var made = Mock.Entry(two.Editor, two.Group(Two), ("Title", "Made between", false));
        made.Times!.LocationChanged = Hour(Swept);

        var now = Joined(one, two, isTurned);

        Assert.Equal(("Two", Hour(40)), (Place(now, false), LastMove(now, false).Time));
        Assert.Equal(Hour(30), now.Entry(Deep).Times!.LocationChanged);
        Assert.Equal(Hour(35), now.Entry(made).Times!.LocationChanged);
        // Thrown away elsewhere before the second opening.
        var thrower = Open(one.Database);
        At(45);
        thrower.Editor.Recycle(thrower.Entry(Deep), "Bin");
        Assert.Equal("Bin", Joined(now, thrower, isTurned).Parent(Deep).Name);
    }

    /// <summary>The client keeps the group before of a group, which tells more than the later opening.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Of_two_openings_the_group_before_of_a_group_tells(bool isTurned)
    {
        var (now, copy) = Both();
        Move(copy, isGroup: true, 40);
        Sweep.Run(copy.Database, Hour(Swept));
        Sweep.Run(now.Database, Hour(LastSwept));

        Assert.Equal("Two", Joined(now, copy, isTurned).Parent(One).Name);
    }

    /// <summary>Times grow by one second for each move, not with each merge.</summary>
    [Fact]
    public void Merges_alone_add_no_time()
    {
        var (now, copy) = Both();
        Move(copy, isGroup: false, 40);
        Sweep.Run(copy.Database, Hour(Swept));
        now = Joined(now, copy);
        var expected = LastMove(now, isGroup: false);
        for (var hour = Swept + 1; hour < Swept + 5; hour++)
        {
            Sweep.Run(copy.Database, Hour(hour));
            now = Joined(now, copy);
            Assert.Equal(expected, LastMove(now, isGroup: false));
        }
    }

    /// <summary>
    /// The client writes the group before of a group as bytes that name none, other ones each time. They do not
    /// say that the group was moved, and are no difference.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_group_before_that_no_version_knows_says_nothing(bool isTurned)
    {
        var (now, copy) = Both();
        foreach (var side in (Side[])[now, copy])
        {
            foreach (var group in side.Root.WithGroups())
            {
                group.PreviousParentGroup = Guid.NewGuid();
            }
        }
        using (var plan = Plan(now.Database, copy.Database))
        {
            Assert.True(plan.IsEmpty, Describe(plan));
        }
        // Made by a clock ahead and never moved: its time is no action after the throw.
        var made = now.Group(One).Times!;
        (made.Created, made.LocationChanged) = (Hour(9), Hour(9));
        Recycle(copy, isGroup: true, 5);

        now = Joined(now, copy, isTurned);

        Assert.Equal("Bin", Place(now, isGroup: true));
    }

    private void Do(Side side, Act act, bool isGroup, int hour)
    {
        switch (act)
        {
            case Act.Throw:
                Recycle(side, isGroup, hour);
                break;
            case Act.Move:
                Move(side, isGroup, hour);
                break;
            case Act.Delete when isGroup:
                At(hour);
                side.Editor.Delete(side.Group(One));
                break;
            case Act.Delete:
                At(hour);
                side.Editor.Delete(side.Entry(Entry));
                break;
            case Act.Restore when isGroup:
                At(hour);
                side.Editor.Restore(side.Group(One));
                break;
            default:
                At(hour);
                side.Editor.Restore(side.Entry(Entry));
                break;
        }
    }
}
