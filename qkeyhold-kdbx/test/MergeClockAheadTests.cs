using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// A device whose clock was far ahead moved or made an item, and all others have that time. What is done
/// afterwards by right clocks counts all the same.
/// </summary>
public sealed class MergeClockAheadTests : RescueTest
{
    /// <summary>The hour of the wrong clock.</summary>
    private const int Ahead = 900;

    /// <summary>What a device does that has not heard of a throw.</summary>
    public enum Later
    {
        Changes,
        Moves,
        ChangesContent,
        AddsContent,
        MovesEntryIn,
        MovesGroupIn,
    }

    private readonly KdbxEntry _entryApart;
    private readonly KdbxGroup _groupApart;

    public MergeClockAheadTests()
    {
        _entryApart = Mock.Entry(Editor, Two, ("Title", "Apart", false));
        _groupApart = Editor.AddGroup(Two, "Apart");
    }

    /// <summary>Entry or group, both ways to merge, both versions of the format.</summary>
    public static MatrixTheoryData<bool, bool, int> Cases =>
        new([false, true], [false, true], [0, 1]);

    /// <summary>The same with what is done, and the limit of versions.</summary>
    public static TheoryData<bool, bool, Later, int> LaterCases
    {
        get
        {
            var data = new TheoryData<bool, bool, Later, int>();
            foreach (var isTurned in (bool[])[false, true])
            {
                foreach (var versions in (int[])[0, 10])
                {
                    data.Add(false, isTurned, Later.Changes, versions);
                    data.Add(false, isTurned, Later.Moves, versions);
                    data.Add(true, isTurned, Later.Changes, versions);
                    data.Add(true, isTurned, Later.Moves, versions);
                    data.Add(true, isTurned, Later.ChangesContent, versions);
                    data.Add(true, isTurned, Later.AddsContent, versions);
                    data.Add(true, isTurned, Later.MovesEntryIn, versions);
                    data.Add(true, isTurned, Later.MovesGroupIn, versions);
                }
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_throw_holds_against_a_move_dated_ahead(bool isGroup, bool isTurned, int minor)
    {
        MoveAhead(isGroup, minor);
        var (old, now) = Both();
        Recycle(now, isGroup, 20);

        Assert.Equal(Hour(Ahead).AddSeconds(1), LastMove(now, isGroup).Time);
        for (var i = 0; i < 2; i++)
        {
            now = Joined(now, old, isTurned);
            Assert.Equal("Bin", Parent(now, isGroup).Name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_right_clocks_a_move_has_the_time_of_the_clock(bool isGroup)
    {
        var side = Open();
        Move(side, isGroup, 4);
        Assert.Equal(Hour(4), LastMove(side, isGroup).Time);

        Recycle(side, isGroup, 5);
        Assert.Equal(Hour(5), LastMove(side, isGroup).Time);
    }

    /// <summary>At the same time as the move, the item would come back out.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_throw_in_the_second_of_a_move_holds(bool isGroup)
    {
        Move(new Side(Base, Editor), isGroup, 4);
        var (old, now) = Both();
        Recycle(now, isGroup, 4);

        Assert.Equal(Hour(4).AddSeconds(1), LastMove(now, isGroup).Time);
        Assert.Equal("Bin", Parent(Joined(now, old), isGroup).Name);
    }

    /// <summary>All have the throw, whose time lies ahead.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_restore_holds_against_that_throw(bool isGroup, bool isTurned, int minor)
    {
        MoveAhead(isGroup, minor);
        Recycle(new Side(Base, Editor), isGroup, 20);
        var (old, now) = Both();
        Restore(now, isGroup, 30);

        now = Joined(now, old, isTurned);

        Assert.NotEqual("Bin", Parent(now, isGroup).Name);
        Recycle(now, isGroup, 40);
        now = Joined(now, old, isTurned);
        Assert.Equal("Bin", Parent(now, isGroup).Name);
    }

    [Theory]
    [MemberData(nameof(LaterCases))]
    public void A_later_action_of_another_device_wins_against_that_throw(
        bool isGroup,
        bool isTurned,
        Later later,
        int versions
    )
    {
        Editor.SetHistoryLimits(versions, -1);
        MoveAhead(isGroup);
        var (old, now) = Both();
        Recycle(old, isGroup, 20);
        Do(now, isGroup, later, 30);

        for (var i = 0; i < 2; i++)
        {
            now = Joined(now, old, isTurned);
            Assert.NotEqual("Bin", Parent(now, isGroup).Name);
        }

        var thrown = Open(now.Database);
        Recycle(thrown, isGroup, 40);
        Assert.Equal("Bin", Parent(Joined(now, thrown, isTurned), isGroup).Name);
    }

    /// <summary>The device that threw it away changed it before. The other one did nothing.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(false, 10)]
    [InlineData(true, 0)]
    public void An_older_content_does_not_undo_that_throw(bool isGroup, int versions)
    {
        Editor.SetHistoryLimits(versions, -1);
        Change(new Side(Base, Editor), isGroup, 1);
        MoveAhead(isGroup);
        var (old, now) = Both();
        Change(now, isGroup, 10);
        Change(now, isGroup, 11);
        Recycle(now, isGroup, 20);

        now = Joined(now, old);

        Assert.Equal("Bin", Parent(now, isGroup).Name);
    }

    /// <summary>Another program dropped what it does not know, and changed nothing else.</summary>
    [Fact]
    public void Lost_unknown_content_does_not_undo_that_throw()
    {
        Editor.SetHistoryLimits(10, -1);
        MoveAhead(isGroup: false);
        Change(new Side(Base, Editor), isGroup: false, 10);
        var (old, now) = Both();
        old.Entry(Entry).AddUnknown(new UnknownElement(0, "Mock", [], []));
        Recycle(now, isGroup: false, 20);

        now = Joined(now, old);

        Assert.Equal("Bin", now.Parent(Entry).Name);
    }

    /// <summary>The wrong clock also dated the content, so only the history shows that a change came later.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_change_of_a_content_dated_ahead_wins_against_that_throw(bool isTurned)
    {
        Editor.SetHistoryLimits(10, -1);
        MoveAhead(isGroup: false);
        Change(new Side(Base, Editor), isGroup: false, Ahead);
        var (old, now) = Both();
        Recycle(old, isGroup: false, 20);
        Change(now, isGroup: false, 30);

        now = Joined(now, old, isTurned);

        Assert.NotEqual("Bin", now.Parent(Entry).Name);
    }

    /// <summary>
    /// Each throw and each restore adds one second, and a merge that brings an item back one more. Once the wrong
    /// time has passed, the clock counts again.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_time_ahead_grows_with_the_actions_only(bool isGroup)
    {
        const int Rounds = 10;
        MoveAhead(isGroup);
        Side[] devices = [Open(), Open(), Open()];
        for (var i = 0; i < Rounds; i++)
        {
            Recycle(devices[i % 3], isGroup, (10 * i) + 20);
            Change(devices[(i + 1) % 3], isGroup, (10 * i) + 22);
            Spread();
            Assert.NotEqual("Bin", Parent(devices[0], isGroup).Name);
            Recycle(devices[(i + 1) % 3], isGroup, (10 * i) + 25);
            Spread();
            Assert.Equal("Bin", Parent(devices[0], isGroup).Name);
            Restore(devices[(i + 2) % 3], isGroup, (10 * i) + 27);
            Spread();
            Assert.NotEqual("Bin", Parent(devices[0], isGroup).Name);
        }

        Assert.Equal(Hour(Ahead).AddSeconds(4 * Rounds), LastMove(devices[0], isGroup).Time);
        Recycle(devices[1], isGroup, Ahead + 1);
        Spread();
        Assert.Equal(
            ("Bin", Hour(Ahead + 1)),
            (Parent(devices[0], isGroup).Name, LastMove(devices[0], isGroup).Time)
        );

        void Spread()
        {
            for (var turn = 1; turn <= 6; turn++)
            {
                devices[turn % 3] = Joined(devices[turn % 3], devices[(turn - 1) % 3]);
            }
        }
    }

    /// <summary>The format has whole seconds only, and a model can hold others.</summary>
    [Fact]
    public void The_time_after_a_part_of_a_second_is_the_next_whole_one()
    {
        var side = Open();
        SetLastMove(side, isGroup: false, Hour(Ahead).AddMilliseconds(500), null);

        Recycle(side, isGroup: false, 20);

        Assert.Equal(Hour(Ahead).AddSeconds(1), LastMove(side, isGroup: false).Time);
    }

    /// <summary>There is no second after the last one.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_throw_after_the_end_of_time_is_no_error(bool isGroup)
    {
        SetLastMove(new Side(Base, Editor), isGroup, DateTime.MaxValue, null);
        var (old, now) = Both();
        Recycle(now, isGroup, 20);

        Assert.Equal(
            DateTime.MaxValue.AddTicks(1 - TimeSpan.TicksPerSecond),
            LastMove(now, isGroup).Time
        );
        Assert.NotEqual("Bin", Parent(Joined(now, old), isGroup).Name);
    }

    /// <summary>Made by the wrong clock and never moved: brought back, thrown away again, and it stays there.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void What_a_clock_ahead_made_goes_by_the_last_action(
        bool isGroup,
        bool isTurned,
        int minor
    )
    {
        MakeAhead(isGroup, minor);
        var (old, now) = Both();
        Recycle(old, isGroup, 20);
        Change(now, isGroup, 30);
        now = Joined(now, old, isTurned);
        Assert.NotEqual("Bin", Parent(now, isGroup).Name);
        var before = Open(now.Database);

        Recycle(now, isGroup, 40);

        now = Joined(now, old, isTurned);
        now = Joined(now, before, isTurned);
        Assert.Equal("Bin", Parent(now, isGroup).Name);
    }

    /// <summary>
    /// Another program threw it away with the time of its clock, changed it in the bin, and drops the group before
    /// when it saves the result. Then only the time of the move says that it was brought back.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void What_a_clock_ahead_made_stays_outside_without_the_group_before(
        bool isGroup,
        bool isTurned,
        int minor
    )
    {
        MakeAhead(isGroup, minor);
        var (old, now) = Both();
        Recycle(old, isGroup, 20);
        SetLastMove(old, isGroup, Hour(20), null);
        Change(now, isGroup, 30);
        Change(old, isGroup, 40);

        for (var i = 0; i < 3; i++)
        {
            now = Joined(now, old, isTurned);
            Assert.NotEqual("Bin", Parent(now, isGroup).Name);
            Assert.Equal(Hour(Ahead).AddSeconds(1), LastMove(now, isGroup).Time);
            SetLastMove(now, isGroup, LastMove(now, isGroup).Time, null);
        }
    }

    private void Do(Side side, bool isGroup, Later later, int hour)
    {
        At(hour);
        switch (later)
        {
            case Later.Changes:
                Change(side, isGroup, hour);
                break;
            case Later.Moves:
                var target = isGroup ? side.Root : side.Group(Inner);
                if (isGroup)
                {
                    side.Editor.Move(side.Group(One), target);
                }
                else
                {
                    side.Editor.Move(side.Entry(Entry), target);
                }
                break;
            case Later.ChangesContent:
                side.Set(Deep, "Notes", "later");
                break;
            case Later.AddsContent:
                Mock.Entry(side.Editor, side.Group(Inner), ("Title", "New", false));
                break;
            case Later.MovesEntryIn:
                side.Editor.Move(side.Entry(_entryApart), side.Group(Inner));
                break;
            case Later.MovesGroupIn:
                side.Editor.Move(side.Group(_groupApart), side.Group(Inner));
                break;
        }
    }

    /// <summary>All have a move into <see cref="RescueTest.Two"/> by the wrong clock.</summary>
    private void MoveAhead(bool isGroup, int minor = 1)
    {
        Base.MarkSaved(Base.Header with { Minor = minor });
        Move(new Side(Base, Editor), isGroup, Ahead);
    }

    private void MakeAhead(bool isGroup, int minor)
    {
        Base.MarkSaved(Base.Header with { Minor = minor });
        KdbxTimes times = isGroup ? One.Times! : Entry.Times!;
        (times.Created, times.LocationChanged) = (Hour(Ahead), Hour(Ahead));
    }

    private void Restore(Side side, bool isGroup, int hour)
    {
        At(hour);
        if (isGroup)
        {
            side.Editor.Restore(side.Group(One));
        }
        else
        {
            side.Editor.Restore(side.Entry(Entry));
        }
    }
}
