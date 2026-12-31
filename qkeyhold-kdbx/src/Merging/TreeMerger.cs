using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>Makes the groups and entries of the result from their places, and names every difference.</summary>
/// <param name="open">The open database.</param>
/// <param name="moves">Knows the last moves.</param>
/// <param name="digest">Compares contents.</param>
/// <param name="limits">Has the limits of the history.</param>
/// <param name="items">Gets the differences.</param>
/// <param name="cancel">Ends the work.</param>
internal sealed class TreeMerger(
    SideIndex open,
    LastMoves moves,
    ContentDigest digest,
    KdbxMeta limits,
    ItemList items,
    CancellationToken cancel
)
{
    private readonly GroupMerger _groups = new(digest);
    private readonly EntryMerger _entries = new(digest, limits);
    private readonly HashSet<Guid> _alive = new(open.Ids);
    private readonly HashSet<Guid> _deleted = new(open.Ids);

    /// <summary>Whether the result has something with a UUID and the merge deleted nothing with it.</summary>
    internal bool IsAlive(Guid id) => _alive.Contains(id) && !_deleted.Contains(id);

    /// <summary>Whether the merge deletes something with a UUID.</summary>
    internal bool IsDeleted(Guid id) => _deleted.Contains(id);

    /// <summary>Makes the root group with everything in it.</summary>
    internal KdbxGroup Merge(MergedGroup root)
    {
        var waiting = new Stack<MergedGroup>([root]);
        while (waiting.TryPop(out var group))
        {
            cancel.ThrowIfCancellationRequested();
            MergeOwn(group);
            (group.IsAlive ? _alive : _deleted).Add(group.Id);
            if (group is { IsAlive: true, Parent: { } parent })
            {
                parent.Node.GroupList.Add(group.Node);
            }
            foreach (
                var entry in ChildOrder.Merge(
                    group.Entries,
                    each => each.Id,
                    EntryIds(group.Open),
                    EntryIds(group.Other),
                    open.Ids,
                    cancel
                )
            )
            {
                cancel.ThrowIfCancellationRequested();
                MergeOwn(entry);
            }
            var below = ChildOrder.Merge(
                group.Groups,
                each => each.Id,
                GroupIds(group.Open),
                GroupIds(group.Other),
                open.Ids,
                cancel
            );
            for (var i = below.Count - 1; i >= 0; i--)
            {
                waiting.Push(below[i]);
            }
        }
        return root.Node;
    }

    private void MergeOwn(MergedGroup group)
    {
        if (group is { Open: { } own, Other: { } second })
        {
            var result = _groups.Merge(own.Group, second.Group);
            group.Node = result.Node;
            items.AddChange(group, result);
            if (
                ChildOrder.Differs(EntryIds(own), EntryIds(second), open.Ids, cancel)
                || ChildOrder.Differs(GroupIds(own), GroupIds(second), open.Ids, cancel)
            )
            {
                items.AddOrder(group);
            }
        }
        else
        {
            ModelCopy.Copy((group.Open ?? group.Other)!.Group, group.Node);
        }
        var move = Move(group);
        items.AddPlace(group, move);
        TraceMerger.Merge(group.Node, group.Open?.Group, group.Other?.Group, move);
        group.Node.Id = group.Id;
    }

    private void MergeOwn(MergedEntry entry)
    {
        var move = Move(entry);
        items.AddPlace(entry, move);
        if (!entry.IsAlive)
        {
            _deleted.Add(entry.Id);
            return;
        }
        _alive.Add(entry.Id);
        KdbxEntry node;
        if (entry is { Open: { } own, Other: { } second })
        {
            var result = _entries.Merge(own.Entry, second.Entry);
            items.AddChange(entry, result);
            node = result.Node;
        }
        else
        {
            node = entry.Open?.Entry ?? DatabaseSnapshot.Entry(entry.Other!.Entry);
        }
        entry.Parent.Node.EntryList.Add(
            TraceMerger.Merge(node, entry.Open?.Entry, entry.Other?.Entry, move)
        );
    }

    private LastMove Move(MergedGroup group) =>
        group.Nested is { } nested
            ? new(group.At(group.PlaceSide)!.Parent!.Id, nested)
            : group.Rescue ?? Move(group.At, group.PlaceSide, moves.At);

    private LastMove Move(MergedEntry entry) =>
        entry.Rescue ?? Move(entry.At, entry.PlaceSide, moves.At);

    private LastMove Move<T>(Func<MergeSide, T?> at, MergeSide side, Func<T, Placed> placed)
        where T : class
    {
        var loser = at(side == MergeSide.Open ? MergeSide.Other : MergeSide.Open);
        return moves.Result(placed(at(side)!), loser is null ? null : placed(loser));
    }

    private static IEnumerable<Guid> EntryIds(GroupPlace? place) =>
        (place?.Group.EntryList ?? []).Select(entry => entry.Id!.Value);

    private static IEnumerable<Guid> GroupIds(GroupPlace? place) =>
        (place?.Group.GroupList ?? []).Select(group => group.Id!.Value);
}
