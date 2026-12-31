using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>An entry and a group that copies of a database throw into the bin. No history is kept.</summary>
public abstract class RescueTest : MergeTest
{
    private protected KdbxEditor Editor { get; }

    /// <summary>The group with <see cref="Entry"/> and <see cref="Inner"/>.</summary>
    private protected KdbxGroup One { get; }

    private protected KdbxGroup Inner { get; }

    private protected KdbxGroup Two { get; }

    private protected KdbxEntry Entry { get; }

    /// <summary>The entry in <see cref="Inner"/>.</summary>
    private protected KdbxEntry Deep { get; }

    private protected RescueTest()
    {
        At(0);
        Editor = Mock.Editor(Base, Clock);
        Editor.SetHistoryLimits(0, -1);
        One = Editor.AddGroup(Base.Root.Group, "One");
        Inner = Editor.AddGroup(One, "Inner");
        Two = Editor.AddGroup(Base.Root.Group, "Two");
        Entry = Mock.Entry(Editor, One, ("Title", "Mock", false));
        Deep = Mock.Entry(Editor, Inner, ("Title", "Deep", false));
    }

    /// <summary>
    /// Merges an old copy that threw the item away before it was changed here. The old copy changed it once
    /// more in the bin, so that the change here is not in the result.
    /// </summary>
    private protected (Side Old, Side Now) Rescued(bool isGroup, bool isTurned = false)
    {
        var (old, now) = Both();
        Recycle(old, isGroup, 5);
        Change(now, isGroup, 7);
        Change(old, isGroup, 8);
        now = Joined(now, old, isTurned);
        Assert.Equal(Home(isGroup), Parent(now, isGroup).Name);
        return (old, now);
    }

    /// <summary>The group the item is in at first.</summary>
    private protected static string Home(bool isGroup) => isGroup ? "Root" : "One";

    /// <summary>Merges copies of both, and checks what is true for every merge.</summary>
    private protected Side Joined(Side one, Side two, bool isTurned = false)
    {
        var (open, other) = isTurned ? (two, one) : (one, two);
        (open, other) = (Open(open.Database), Open(other.Database));
        Merge(open, other);
        return Open(open.Database);
    }

    private protected void Recycle(Side side, bool isGroup, int hour)
    {
        At(hour);
        Recycle(side, isGroup);
    }

    private protected void Recycle(Side side, bool isGroup)
    {
        if (isGroup)
        {
            side.Editor.Recycle(side.Group(One), "Bin");
        }
        else
        {
            side.Editor.Recycle(side.Entry(Entry), "Bin");
        }
    }

    /// <summary>Moves the item into <see cref="Two"/>.</summary>
    private protected void Move(Side side, bool isGroup, int hour)
    {
        At(hour);
        if (isGroup)
        {
            side.Editor.Move(side.Group(One), side.Group(Two));
        }
        else
        {
            side.Editor.Move(side.Entry(Entry), side.Group(Two));
        }
    }

    private protected void Change(Side side, bool isGroup, int hour)
    {
        At(hour);
        if (isGroup)
        {
            side.Editor.Change(side.Group(One), draft => draft.Notes = $"{hour}");
        }
        else
        {
            side.Set(Entry, "Notes", $"{hour}");
        }
    }

    /// <summary>Moves the item at the time the clock has.</summary>
    private protected void MoveInto(Side side, bool isGroup, KdbxGroup target)
    {
        if (isGroup)
        {
            side.Editor.Move(side.Group(One), target);
        }
        else
        {
            side.Editor.Move(side.Entry(Entry), target);
        }
    }

    /// <summary>The name of the group the item is in, or null when it is gone.</summary>
    private protected string? Place(Side side, bool isGroup) =>
        (isGroup ? side.Find(One) is null : side.Find(Entry) is null)
            ? null
            : Parent(side, isGroup).Name;

    private protected KdbxGroup Parent(Side side, bool isGroup) =>
        isGroup ? side.Parent(One) : side.Parent(Entry);

    private protected (DateTime? Time, Guid? Previous) LastMove(Side side, bool isGroup) =>
        isGroup
            ? (side.Group(One).Times!.LocationChanged, side.Group(One).PreviousParentGroup)
            : (side.Entry(Entry).Times!.LocationChanged, side.Entry(Entry).PreviousParentGroup);

    private protected void SetLastMove(Side side, bool isGroup, DateTime? time, Guid? previous)
    {
        if (isGroup)
        {
            var group = side.Group(One);
            (group.Times!.LocationChanged, group.PreviousParentGroup) = (time, previous);
        }
        else
        {
            var entry = side.Entry(Entry);
            (entry.Times!.LocationChanged, entry.PreviousParentGroup) = (time, previous);
        }
    }
}
