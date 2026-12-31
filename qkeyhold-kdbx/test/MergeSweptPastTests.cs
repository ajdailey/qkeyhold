using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What a copy knew when another client opened it and dated the last move of everything anew.</summary>
public sealed class MergeSweptPastTests : RescueTest
{
    /// <summary>The hour at which the client opened its copy.</summary>
    private const int Swept = 50;

    /// <summary>What both versions have beside a move.</summary>
    public enum InCommon
    {
        Nothing,
        EntryChange,
        EntryChangeInHistory,
        GroupChange,
        NewEntry,
        NewGroup,
        Deletion,
        ChangeAhead,
        EachItsOwnChange,
    }

    /// <summary>What both have, entry or group, both ways to merge.</summary>
    public static MatrixTheoryData<InCommon, bool, bool> InCommonCases =>
        new(Enum.GetValues<InCommon>(), [false, true], [false, true]);

    /// <summary>
    /// The item was moved before both versions parted. Something later that both have tells that the copy knew of
    /// it, so what its user did came afterwards. Without that a move with a time holds, outside of the bin.
    /// </summary>
    [Theory]
    [MemberData(nameof(InCommonCases))]
    public void What_both_have_tells_which_moves_the_copy_knew(
        InCommon common,
        bool isGroup,
        bool isTurned
    )
    {
        Editor.SetHistoryLimits(10, -1);
        var third = Editor.AddGroup(Base.Root.Group, "Three");
        var gone = Mock.Entry(Editor, third, ("Title", "Gone", false));
        var side = new Side(Base, Editor);
        Move(side, isGroup, 5);
        At(common == InCommon.ChangeAhead ? 900 : 6);
        switch (common)
        {
            case InCommon.Nothing
            or InCommon.EachItsOwnChange
            or InCommon.NewEntry
            or InCommon.NewGroup:
                break;
            case InCommon.GroupChange:
                Editor.Change(third, draft => draft.Notes = "Both");
                break;
            case InCommon.Deletion:
                Editor.Delete(gone);
                break;
            default:
                Mock.Set(Editor, gone, "Notes", "Both");
                break;
        }
        var made =
            common == InCommon.NewEntry ? Mock.Entry(Editor, third, ("Title", "New", false)) : null;
        var group = common == InCommon.NewGroup ? Editor.AddGroup(third, "New") : null;
        var (now, copy) = Both();
        // Each changed it since, so that only the time of its making is the same.
        foreach (var (each, hour) in ((Side, int)[])[(now, 7), (copy, 8)])
        {
            At(hour);
            if (made is not null)
            {
                each.Set(made, "Notes", $"{hour}");
            }
            if (common == InCommon.EachItsOwnChange)
            {
                each.Set(gone, "Notes", $"{hour}");
            }
            if (group is not null)
            {
                each.Editor.Change(each.Group(group), draft => draft.Notes = $"{hour}");
            }
        }
        if (common == InCommon.EntryChangeInHistory)
        {
            At(isTurned ? 45 : 7);
            now.Set(gone, "Notes", "Here");
        }
        var moved = Open(copy.Database);
        Recycle(copy, isGroup, 40);
        MoveInto(moved, isGroup, moved.Group(third));
        // The client keeps what a group was in before, which would tell it alone.
        moved.Group(One).PreviousParentGroup = null;
        Sweep.Run(copy.Database, Hour(Swept));
        Sweep.Run(moved.Database, Hour(Swept));

        var isKnown =
            common is not (InCommon.Nothing or InCommon.ChangeAhead or InCommon.EachItsOwnChange);
        Assert.Equal(isKnown ? "Bin" : "Two", Place(Joined(now, copy, isTurned), isGroup));
        Assert.Equal(isKnown ? "Three" : "Two", Place(Joined(now, moved, isTurned), isGroup));

        // What was moved since holds.
        Move(now, isGroup, 46);
        At(47);
        var inner = now.Editor.AddGroup(now.Root, "Four");
        MoveInto(now, isGroup, inner);
        Assert.Equal("Four", Place(Joined(now, copy, isTurned), isGroup));
        Assert.Equal("Four", Place(Joined(now, moved, isTurned), isGroup));
    }
}
