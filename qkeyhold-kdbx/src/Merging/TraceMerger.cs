using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Merges what the use of an item leaves in it, which is no change of its own: the last access, the count of
/// uses, and with its place the time of the move and the group before.
/// </summary>
internal static class TraceMerger
{
    /// <summary>Gives an entry of the result the traces of both versions.</summary>
    /// <param name="node">The entry, which can be the object of the open database.</param>
    /// <param name="open">It in the open database, or null.</param>
    /// <param name="other">It in the other version, or null.</param>
    /// <param name="move">Its last move.</param>
    /// <returns>The entry, or a copy with other traces.</returns>
    internal static KdbxEntry Merge(
        KdbxEntry node,
        KdbxEntry? open,
        KdbxEntry? other,
        LastMove move
    )
    {
        var times = Times(node.Times, open?.Times, other?.Times, move.Time);
        if (node.PreviousParentGroup == move.Previous && AreSame(node.Times, times))
        {
            return node;
        }
        if (node == open)
        {
            node = new KdbxEntry { History = open.History };
            ModelCopy.Copy(open, node);
        }
        (node.PreviousParentGroup, node.Times) = (move.Previous, times);
        return node;
    }

    /// <summary>
    /// The same for a group. Which groups are open in the tree and which entry stands on top stays as in the
    /// open database.
    /// </summary>
    internal static void Merge(KdbxGroup node, KdbxGroup? open, KdbxGroup? other, LastMove move)
    {
        node.Times = Times(node.Times, open?.Times, other?.Times, move.Time);
        node.PreviousParentGroup = move.Previous;
        if (open is not null)
        {
            node.IsExpanded = open.IsExpanded;
            node.LastTopVisibleEntry = open.LastTopVisibleEntry;
        }
    }

    private static KdbxTimes? Times(
        KdbxTimes? own,
        KdbxTimes? open,
        KdbxTimes? other,
        DateTime? moved
    )
    {
        if (open is null && other is null && moved is null)
        {
            return own;
        }
        var from = own ?? new KdbxTimes();
        var times = new KdbxTimes
        {
            Created = from.Created,
            Modified = from.Modified,
            Accessed = MergeTime.Latest(open?.Accessed, other?.Accessed),
            Expiry = from.Expiry,
            Expires = from.Expires,
            UsageCount =
                open?.UsageCount is null || other?.UsageCount > open.UsageCount
                    ? other?.UsageCount ?? open?.UsageCount
                    : open.UsageCount,
            LocationChanged = moved,
        };
        times.ShareUnknown(from);
        return times;
    }

    private static bool AreSame(KdbxTimes? one, KdbxTimes? other) =>
        one is null || other is null
            ? one == other
            : one.Accessed == other.Accessed
                && one.UsageCount == other.UsageCount
                && one.LocationChanged == other.LocationChanged;
}
