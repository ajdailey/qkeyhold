using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Finds the place of every group and entry in the result, and which of them the result has. A move counts by
/// its time, and one to the recycle bin like a deletion: it loses against a later change.
/// </summary>
/// <param name="open">The open database.</param>
/// <param name="other">The other version.</param>
/// <param name="bin">The version whose recycle bin the result has.</param>
/// <param name="actions">Tells when something was done last.</param>
/// <param name="mostDepth">The most groups inside each other.</param>
/// <param name="cancel">Ends the work.</param>
internal sealed class PlaceMerger(
    SideIndex open,
    SideIndex other,
    MergeSide bin,
    ActionTimes actions,
    int mostDepth,
    CancellationToken cancel
)
{
    private readonly Dictionary<Guid, MergedGroup> _groups = new(open.Ids);

    /// <summary>Those that got their other place to break a circle.</summary>
    private readonly HashSet<MergedGroup> _switched = [];

    /// <summary>
    /// The groups that one version threw into its recycle bin and the other did not, with those of the other.
    /// </summary>
    private readonly List<(MergedGroup Group, SideIndex Without)> _recycled = [];

    /// <summary>Builds the tree of the result, with the deleted ones still in it.</summary>
    /// <returns>The root group.</returns>
    internal MergedGroup Merge()
    {
        foreach (var place in open.GroupOrder.Until(cancel))
        {
            Add(place.Id, place, other.Groups.GetValueOrDefault(place.Id));
        }
        foreach (var place in other.GroupOrder.Until(cancel))
        {
            if (!_groups.ContainsKey(place.Id))
            {
                Add(place.Id, null, place);
            }
        }
        // First the entries: whether a group stays in the bin depends on what stays in it.
        foreach (var (id, place) in open.Entries.Until(cancel))
        {
            Add(id, place, other.Entries.GetValueOrDefault(id));
        }
        foreach (var (id, place) in other.Entries.Until(cancel))
        {
            if (!open.Entries.ContainsKey(id))
            {
                Add(id, null, place);
            }
        }
        DecideRecycled();

        var root = _groups[open.RootId];
        foreach (var group in _groups.Values.Until(cancel).Where(group => group != root))
        {
            group.Parent = _groups[group.At(group.PlaceSide)!.Parent!.Id];
        }
        BreakCircles(root);
        NestBin();
        foreach (var group in _groups.Values.Until(cancel))
        {
            group.Parent?.Groups.Add(group);
        }
        MarkAlive(root);
        return root;
    }

    /// <summary>Returns a group of the result, or null.</summary>
    internal MergedGroup? Find(Guid? id) =>
        id is { } known && _groups.GetValueOrDefault(known) is { IsAlive: true } group
            ? group
            : null;

    private void Add(Guid id, GroupPlace? one, GroupPlace? two)
    {
        var group = new MergedGroup(id, one, two)
        {
            IsDoomed =
                // Both have the root group.
                (one is null || two is null)
                && IsDeleted(id, one is null, (one ?? two)!.Group.Times, (one ?? two)!.Parent),
            PlaceSide =
                one is null ? MergeSide.Other
                : two?.Parent is null ? MergeSide.Open
                : IsOldBin(one, two) ? bin
                : Choose(Placement(open, one), Placement(other, two)),
        };
        _groups.Add(id, group);
        if (
            one?.Parent is { } own
            && two?.Parent is { } second
            && own.Id != second.Id
            && !IsOldBin(one, two)
            && IsThrown(own, open, other) != IsThrown(second, other, open)
        )
        {
            _recycled.Add((group, IsThrown(own, open, other) ? other : open));
        }
    }

    private void Add(Guid id, EntryPlace? one, EntryPlace? two)
    {
        LastMove? rescue = null;
        var side =
            one is null ? MergeSide.Other
            : two is null ? MergeSide.Open
            : Choose(one, two, out rescue);
        var isAlive =
            (one is not null && two is not null)
            || !IsDeleted(id, one is null, (one ?? two)!.Entry.Times, (one ?? two)!.Parent);
        var parent = _groups[(side == MergeSide.Open ? one : two)!.Parent.Id];
        parent.Entries.Add(
            new MergedEntry(id, one, two, parent, side, isAlive) { Rescue = rescue }
        );
    }

    /// <summary>
    /// A group that was thrown away comes back when something was done later to it, or to what the result has
    /// in it. The innermost groups are decided first, because one that stays in the bin does not count for
    /// the group around it.
    /// </summary>
    private void DecideRecycled()
    {
        Dictionary<GroupPlace, GroupActions> known = [];
        // It reads every entry of the groups once more.
        var asksForOrder = _recycled.Exists(each =>
            each.Group is { Open.Group.Times: var one, Other.Group.Times: var two }
            && (each.Without == other ? IsRightAfter(one, two) : IsRightAfter(two, one))
        );
        foreach (
            var (group, without) in _recycled.OrderByDescending(each =>
                each.Without.Groups[each.Group.Id].Depth
            )
        )
        {
            var side = without == open ? MergeSide.Open : MergeSide.Other;
            var recycled = side == MergeSide.Open ? MergeSide.Other : MergeSide.Open;
            var (thrown, outside) = (group.At(recycled)!.Group.Times, group.At(side)!.Group.Times);
            var there = Known(without.Groups[group.Id]);
            // When nobody can tell which came first, it goes outside of the bin, where it is seen.
            group.IsRescued =
                MergeTime.Compare(thrown?.LocationChanged, there.Last) <= 0
                || (IsRightAfter(thrown, outside) && there.CanFollow);
            group.PlaceSide = group.IsRescued ? side : recycled;
            if (group.IsRescued)
            {
                group.Rescue = Rescue(
                    thrown,
                    group.At(recycled)!.Parent!,
                    outside,
                    group.At(side)!.Group.PreviousParentGroup
                );
            }

            GroupActions Known(GroupPlace place)
            {
                cancel.ThrowIfCancellationRequested();
                if (known.TryGetValue(place, out var earlier))
                {
                    return earlier;
                }
                var here = _groups[place.Id];
                // Also entries that were changed elsewhere and moved into the group by the other version.
                var found = new GroupActions(
                    !here.IsDoomed || here.Entries.Exists(entry => entry.IsAlive),
                    // Those of a deleted group count for nobody.
                    ActionTimes.Last(place, here.At(recycled)),
                    ActionTimes.CanFollow(place, here.At(recycled))
                );
                foreach (var entry in here.Entries.Until(cancel).Where(entry => entry.IsAlive))
                {
                    if (entry.At(side) is { } own)
                    {
                        var same = entry.At(recycled);
                        found = found.With(
                            actions.Last(own, same),
                            asksForOrder && !found.CanFollow && actions.CanFollow(own, same)
                        );
                    }
                }
                // As deep as the reader allows.
                foreach (var each in place.Group.GroupList.Until(cancel))
                {
                    var below = _groups[each.Id!.Value];
                    // What was thrown into a bin inside does not save the group around it.
                    if (
                        below.At(below.PlaceSide)!.Parent!.Id == place.Id
                        && below.At(side) != without.Bin
                        && Known(below.At(side)!) is { IsAlive: true } inside
                    )
                    {
                        found = found.With(inside.Last, inside.CanFollow) with { IsAlive = true };
                    }
                }
                return known[place] = found;
            }
        }
    }

    /// <summary>Whether the version that does not have an item deleted it after its last action.</summary>
    private bool IsDeleted(Guid id, bool isInOther, KdbxTimes? times, GroupPlace? around)
    {
        var without = isInOther ? open : other;
        return without.HasNote(id)
            && MergeTime.IsDeleted(
                without.DeletedAt(id),
                actions.Last(MergeTime.Action(times), around, without)
            );
    }

    /// <summary>
    /// Whether a group is the bin of one version, and is in the bin of the other, which the result has. It
    /// stays there, whatever happened in it: <see cref="NestBin"/> put it there.
    /// </summary>
    private bool IsOldBin(GroupPlace one, GroupPlace two) =>
        bin == MergeSide.Open
            ? one.IsRecycled && two == other.Bin
            : two.IsRecycled && one == open.Bin;

    private static Placed Placement(SideIndex side, GroupPlace group) =>
        new(
            group.Parent!.Id,
            group.Group.Times?.LocationChanged,
            side.Translate(group.Group.PreviousParentGroup),
            side.IsInBin(group.Parent.Id)
        );

    private static Placed Placement(SideIndex side, EntryPlace entry) =>
        new(
            entry.Parent.Id,
            entry.Entry.Times?.LocationChanged,
            side.Translate(entry.Entry.PreviousParentGroup),
            side.IsInBin(entry.Parent.Id)
        );

    /// <summary>
    /// Whether something in a group was thrown away: into the bin of one of the versions, or into a group in the
    /// bin that the other version has there too or not at all, as an older bin that a merge put there. A group
    /// that it has elsewhere can come back with what is in it.
    /// </summary>
    private static bool IsThrown(GroupPlace parent, SideIndex side, SideIndex without) =>
        parent == side.Bin
        || parent.Id == without.Bin?.Id
        || (
            parent.IsRecycled
            && without.Groups.GetValueOrDefault(parent.Id) is null or { IsRecycled: true }
        );

    /// <summary>
    /// Whether a throw was dated one second after the last move. An editor does that when the move lies ahead, and
    /// then the time does not say whether a change came before the throw or after it.
    /// </summary>
    /// <param name="thrown">The times of the item in the version that threw it away.</param>
    /// <param name="outside">Its times in the other one.</param>
    private static bool IsRightAfter(KdbxTimes? thrown, KdbxTimes? outside) =>
        outside?.LocationChanged is { } moved
        && MergeTime.Compare(thrown?.LocationChanged, Clock.Next(moved)) == 0;

    /// <summary>
    /// The move that keeps an item outside of the bin of one version, also when what decided it is not in the
    /// result any more: a merge with the same version again sees a move that was made one second after the throw.
    /// </summary>
    /// <remarks>
    /// Not the time of what decided it: that would undo a move of the user in between, and a throw after a
    /// change of a clock ahead of time.
    /// </remarks>
    /// <param name="thrown">The times of the item in that version.</param>
    /// <param name="bin">The group it was thrown into.</param>
    /// <param name="outside">Its times in the other one.</param>
    /// <param name="previous">The group it was in before in the other one.</param>
    /// <returns>Null when the other version has a later move, which says the same.</returns>
    private static LastMove? Rescue(
        KdbxTimes? thrown,
        GroupPlace bin,
        KdbxTimes? outside,
        Guid? previous
    )
    {
        var own = outside?.LocationChanged;
        if (
            MergeTime.Seconds(thrown?.LocationChanged) is { } time
            && MergeTime.Compare(time, own) >= 0
        )
        {
            return new(bin.Id, Clock.Next(time));
        }
        // The time of its making says nothing alone, and other programs drop the group before.
        return ActionTimes.WasNeverMoved(outside, previous)
            ? new(bin.Id, own is { } made ? Clock.Next(made) : null)
            : null;
    }

    /// <summary>The version whose place an entry gets that both have.</summary>
    /// <param name="one">It in the open database.</param>
    /// <param name="two">It in the other version.</param>
    /// <param name="rescue">As <see cref="MergedGroup.Rescue"/>.</param>
    private MergeSide Choose(EntryPlace one, EntryPlace two, out LastMove? rescue)
    {
        rescue = null;
        var isThrown = IsThrown(one.Parent, open, other);
        var isThrownThere = IsThrown(two.Parent, other, open);
        if (one.Parent.Id == two.Parent.Id || isThrown == isThrownThere)
        {
            return Choose(Placement(open, one), Placement(other, two));
        }
        // What went there in a group that both have follows the group. When nobody can tell which came first, it goes
        // outside of the bin, where it is seen.
        var (thrown, outside) = isThrown ? (one, two) : (two, one);
        var last = actions.Last(outside, thrown);
        var staysThrown =
            MergeTime.Compare(thrown.Entry.Times?.LocationChanged, last) > 0
            && !(
                IsRightAfter(thrown.Entry.Times, outside.Entry.Times)
                && actions.CanFollow(outside, thrown)
            );
        if (!staysThrown)
        {
            rescue = Rescue(
                thrown.Entry.Times,
                thrown.Parent,
                outside.Entry.Times,
                outside.Entry.PreviousParentGroup
            );
        }
        return staysThrown == isThrown ? MergeSide.Open : MergeSide.Other;
    }

    /// <summary>The version whose place an item gets that both have, by the time of the move.</summary>
    private static MergeSide Choose(Placed one, Placed two)
    {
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
        // The one that came from the place of the other was moved later.
        var (isAfter, isBefore) = (one.Previous == two.Parent, two.Previous == one.Parent);
        return isAfter != isBefore ? Side(isAfter) : Side(one.Parent.CompareTo(two.Parent) < 0);

        static MergeSide Side(bool isOpen) => isOpen ? MergeSide.Open : MergeSide.Other;
    }

    /// <summary>
    /// Two groups can each be moved into the other. The move that was made first is undone, until every group
    /// leads to the root group. One that keeps a group outside of the bin comes last: undone, it would take a
    /// later change into the bin.
    /// </summary>
    private void BreakCircles(MergedGroup root)
    {
        HashSet<MergedGroup> safe = [root];
        foreach (var start in _groups.Values)
        {
            cancel.ThrowIfCancellationRequested();
            while (true)
            {
                List<MergedGroup> path = [];
                HashSet<MergedGroup> seen = [];
                var group = start;
                while (!safe.Contains(group) && seen.Add(group))
                {
                    path.Add(group);
                    if (path.Count > mostDepth)
                    {
                        // Without the circle, if there is one, it would still be too deep.
                        throw new MergeRefusedException(MergeRefusal.TooLarge);
                    }
                    group = group.Parent!;
                }
                if (safe.Contains(group))
                {
                    safe.UnionWith(path);
                    break;
                }
                Undo(path[path.IndexOf(group)..], root);
            }
        }
    }

    private void Undo(List<MergedGroup> circle, MergedGroup root)
    {
        var first = circle
            .Where(group =>
                group is { Open: not null, Other: not null } && !_switched.Contains(group)
            )
            .OrderBy(group => group.IsRescued)
            .ThenBy(group =>
                MergeTime.Seconds(group.At(group.PlaceSide)!.Group.Times?.LocationChanged)
            )
            .ThenBy(group => group.Id)
            .FirstOrDefault(group => group.Open!.Parent!.Id != group.Other!.Parent!.Id);
        if (first is null)
        {
            // Neither version has a circle, so one of the moves can always be undone.
            circle[0].Parent = root;
            return;
        }
        _switched.Add(first);
        first.Rescue = null;
        first.PlaceSide = first.PlaceSide == MergeSide.Open ? MergeSide.Other : MergeSide.Open;
        first.Parent = _groups[first.At(first.PlaceSide)!.Parent!.Id];
    }

    /// <summary>
    /// When both versions made a recycle bin of their own, one goes into the other, so that what was thrown
    /// away does not come back.
    /// </summary>
    private void NestBin()
    {
        var (winner, loser) = bin == MergeSide.Open ? (open, other) : (other, open);
        if (
            winner.Bin is not { } present
            || loser.Bin is not { } old
            // The winner knows the group and does not use it as its bin.
            || winner.Groups.ContainsKey(old.Id)
        )
        {
            return;
        }
        var (into, nested) = (_groups[present.Id], _groups[old.Id]);
        for (var group = into; group is not null; group = group.Parent)
        {
            if (group == nested)
            {
                return;
            }
        }
        nested.Parent = into;
        nested.Nested = MergeTime.Latest(
            old.Group.Times?.LocationChanged,
            winner.Database.Meta.RecycleBinChanged
        );
    }

    /// <summary>A deleted group stays as long as something in it does.</summary>
    private void MarkAlive(MergedGroup root)
    {
        List<MergedGroup> order = [];
        var open = new Stack<MergedGroup>([root]);
        while (open.TryPop(out var group))
        {
            cancel.ThrowIfCancellationRequested();
            order.Add(group);
            group.Groups.ForEach(open.Push);
        }
        for (var i = order.Count - 1; i >= 0; i--)
        {
            var group = order[i];
            group.IsAlive =
                !group.IsDoomed
                || group.Entries.Exists(entry => entry.IsAlive)
                || group.Groups.Exists(each => each.IsAlive);
        }
    }

    /// <summary>What was done to a group and in it, in the version that did not throw it away.</summary>
    /// <param name="IsAlive">Whether the result has the group.</param>
    /// <param name="Last">When something was done last.</param>
    /// <param name="CanFollow">Whether something can have come after a throw whose own time is not known.</param>
    private readonly record struct GroupActions(bool IsAlive, DateTime? Last, bool CanFollow)
    {
        internal GroupActions With(DateTime? last, bool canFollow) =>
            new(IsAlive, MergeTime.Latest(Last, last), CanFollow || canFollow);
    }

    /// <summary>What one version says about the place of an item.</summary>
    /// <param name="Parent">The group it is in.</param>
    /// <param name="Moved">When it went there.</param>
    /// <param name="Previous">The group it was in before.</param>
    /// <param name="IsInBin">Whether the group it is in is the bin or in it.</param>
    private readonly record struct Placed(
        Guid Parent,
        DateTime? Moved,
        Guid? Previous,
        bool IsInBin
    );
}
