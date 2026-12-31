using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>What one version says about the place of an item.</summary>
/// <param name="Parent">The group it is in.</param>
/// <param name="Moved">When it went there. With <see cref="IsSwept"/> it was then or earlier.</param>
/// <param name="Previous">The group it was in before, or null when no version knows that group.</param>
internal readonly record struct Placed(Guid Parent, DateTime? Moved, Guid? Previous)
{
    /// <summary>Whether the group it is in is the bin or in it.</summary>
    internal bool IsInBin { get; init; }

    /// <summary>Whether the time is that of a <see cref="MoveSweep"/>: nobody knows when it was moved.</summary>
    internal bool IsSwept { get; init; }

    /// <summary>When it was made.</summary>
    internal DateTime? Made { get; init; }

    /// <summary>Whether it is known to be where it was made.</summary>
    internal bool WasNeverMoved =>
        !IsSwept && Previous is null && MergeTime.Compare(Moved, Made) == 0;

    /// <summary>When it was moved, or null when that is not known.</summary>
    internal DateTime? Known => IsSwept ? null : Moved;

    internal LastMove Move => new(Previous, Moved, IsSwept);
}

/// <summary>Compares the last moves of an item in both versions, and dates that of the result.</summary>
/// <param name="open">The open database.</param>
/// <param name="other">The other version.</param>
/// <param name="cancel">Ends the work.</param>
internal sealed class LastMoves(SideIndex open, SideIndex other, CancellationToken cancel)
{
    /// <summary>
    /// The time until which a swept version knew the moves of the other one, or null when that is not known.
    /// </summary>
    private readonly DateTime? _shared = MergeTime.Latest(open.SweptAt, other.SweptAt) is { } swept
        ? SharedPast.Find(open, other, swept, cancel)
        : null;

    internal Placed At(GroupPlace group) =>
        At(group.Side, group.Parent, group.Group.Times, group.Group.PreviousParentGroup);

    internal Placed At(EntryPlace entry) =>
        At(entry.Parent.Side, entry.Parent, entry.Entry.Times, entry.Entry.PreviousParentGroup);

    /// <summary>The version whose place an item gets that both have, by the time of the move.</summary>
    internal MergeSide Last(Placed one, Placed two)
    {
        if (one.IsSwept != two.IsSwept)
        {
            return Side(one.IsSwept ? IsBefore(two, one) : !IsBefore(one, two));
        }
        // The one that came from the place of the other was moved later.
        var (isAfter, isBefore) = (one.Previous == two.Parent, two.Previous == one.Parent);
        if (one.IsSwept && one.Parent != two.Parent && isAfter != isBefore)
        {
            return Side(isAfter);
        }
        var order = MergeTime.Compare(one.Moved, two.Moved);
        if (order != 0 || one == two)
        {
            return Side(order >= 0);
        }
        if (one.Parent == two.Parent)
        {
            return Side(Nullable.Compare(one.Previous, two.Previous) > 0);
        }
        if (one.IsInBin != two.IsInBin)
        {
            // Outside of the bin it is seen.
            return Side(two.IsInBin);
        }
        return isAfter != isBefore ? Side(isAfter) : Side(one.Parent.CompareTo(two.Parent) < 0);

        static MergeSide Side(bool isOpen) => isOpen ? MergeSide.Open : MergeSide.Other;
    }

    /// <summary>
    /// Whether a move with a time was made before one that lost its own. If nothing tells, it was not: the move
    /// that somebody made for certain holds.
    /// </summary>
    private bool IsBefore(Placed known, Placed swept) =>
        known.Parent != swept.Parent
        && (
            IsHeard(known, swept)
            || (
                swept.Previous == known.Parent
                && known.Previous != swept.Parent
                && MergeTime.Compare(known.Moved, swept.Moved) <= 0
            )
        );

    /// <summary>
    /// Whether the swept version, which has the item in another place, had the place of the other one before. It
    /// did not when the item came from the place it has there.
    /// </summary>
    private bool IsHeard(Placed known, Placed swept) =>
        known.WasNeverMoved
        || (
            known.Previous != swept.Parent
            && _shared is { } shared
            && MergeTime.Compare(known.Moved, shared) <= 0
        );

    /// <summary>
    /// When an item was moved last, or null when the version that threw it away has that too: it has the same
    /// place and time, or the item was never moved and has the time of its making. Any other move can have been
    /// made after the throw, also one back to where the item was.
    /// </summary>
    /// <param name="item">It in the other version.</param>
    /// <param name="thrown">It in the version that threw it, or a group around it, away.</param>
    internal DateTime? Unheard(Placed item, Placed thrown)
    {
        if (item.IsSwept || thrown.IsSwept)
        {
            // Of two times that were swept, the later one is of the version that somebody used last.
            var isLater =
                item.Parent != thrown.Parent
                && (
                    item.IsSwept
                        ? thrown.IsSwept && MergeTime.Compare(item.Moved, thrown.Moved) >= 0
                        : !IsHeard(item, thrown)
                );
            return isLater ? item.Moved : null;
        }
        if (MergeTime.Compare(item.Moved, thrown.Moved) == 0)
        {
            // In another place it can be a rescue that an earlier merge wrote.
            return item.Parent == thrown.Parent ? null : item.Moved;
        }
        return item.WasNeverMoved ? null : item.Moved;
    }

    /// <summary>
    /// Whether nobody can tell from its time whether a throw came before something else or after it: the time was
    /// swept, or it is one second after the last move. An editor dates a throw so when that move lies ahead.
    /// </summary>
    /// <param name="thrown">The item in the version that threw it away.</param>
    /// <param name="outside">It in the other one.</param>
    internal static bool IsUndated(Placed thrown, Placed outside) =>
        thrown.IsSwept
        || (outside.Moved is { } moved && MergeTime.Compare(thrown.Moved, Clock.Next(moved)) == 0);

    /// <summary>
    /// The move that keeps an item outside of the bin of one version, also when what decided it is not in the
    /// result any more: a merge with the same version again sees a move that was made one second after the throw.
    /// </summary>
    /// <remarks>
    /// Not the time of what decided it: that would undo a move of the user in between, and a throw after a
    /// change of a clock ahead of time.
    /// </remarks>
    /// <param name="thrown">The item in that version.</param>
    /// <param name="outside">It in the other one.</param>
    /// <returns>
    /// Null when the other version has a later move, which says the same, or when <see cref="Result"/> dates it.
    /// </returns>
    internal static LastMove? Rescue(Placed thrown, Placed outside)
    {
        if (thrown.IsSwept && !outside.IsSwept)
        {
            // Its time is that of the opening, after which it would undo what others did in between.
            return Against(outside, thrown);
        }
        if (
            MergeTime.Seconds(thrown.Moved) is { } time
            && MergeTime.Compare(time, outside.Moved) >= 0
        )
        {
            return new(thrown.Parent, Clock.Next(time));
        }
        // The time of its making says nothing alone, and other programs drop the group before.
        return outside.WasNeverMoved
            ? new(thrown.Parent, outside.Moved is { } made ? Clock.Next(made) : null)
            : null;
    }

    /// <summary>
    /// The last move that the result notes for an item. A swept time never stays: beside the times of the other
    /// version nobody could tell it from that of a move, and the next merge would undo real ones.
    /// </summary>
    /// <param name="winner">The item in the version whose place it gets.</param>
    /// <param name="loser">It in the other one, or null.</param>
    internal LastMove Result(Placed winner, Placed? loser)
    {
        if (!winner.IsSwept)
        {
            return (loser is { IsSwept: true } swept ? Against(winner, swept) : null)
                ?? winner.Move;
        }
        if (loser is { } beaten && beaten.Parent != winner.Parent)
        {
            return new(
                beaten.Parent,
                (beaten.Moved ?? winner.Made) is { } moved ? Clock.Next(moved) : null
            );
        }
        // With both swept, the result is as a version that was swept at the first time and used since.
        if (
            open.SweptAt is { } one
            && other.SweptAt is { } two
            && (one < two ? one : two) is var first
            && MergeTime.Compare(winner.Made, first) <= 0
        )
        {
            return new(winner.Previous, first);
        }
        return new(
            winner.Previous,
            winner.Made is not { } made ? null
                : winner.IsInBin ? Clock.Next(made)
                : made
        );
    }

    /// <summary>
    /// The move that says that an item came from its place in a swept version. After this merge both have more in
    /// common, and the next one would take the swept place for the later one.
    /// </summary>
    /// <returns>Null when the item is in the same place in both, or was moved after the opening.</returns>
    private static LastMove? Against(Placed known, Placed swept) =>
        known.Parent == swept.Parent || MergeTime.Compare(known.Moved, swept.Moved) > 0
            ? null
            : new(swept.Parent, known.Moved);

    private Placed At(SideIndex side, GroupPlace? parent, KdbxTimes? times, Guid? previous)
    {
        var before = side.Translate(previous);
        return new(
            parent?.Id ?? Guid.Empty,
            times?.LocationChanged,
            before is { } id && (open.Knows(id) || other.Knows(id)) ? id : null
        )
        {
            IsInBin = parent is not null && side.IsInBin(parent.Id),
            IsSwept = parent is not null && side.IsSwept(times),
            Made = times?.Created,
        };
    }
}
