using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Finds the second at which another program dated the last move of everything, as some do with each file they
/// open. Such a time says only that the item was not moved later.
/// </summary>
internal static class MoveSweep
{
    /// <summary>One in so many of the groups, and of the entries, may have an earlier move.</summary>
    private const int Share = 10;

    /// <summary>Finds the sweep of one version.</summary>
    /// <param name="groups">Its groups, the root group first.</param>
    /// <param name="entries">Its entries.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>The whole second, or null when there is none.</returns>
    /// <remarks>
    /// Of the groups and of the entries that have no later move, nine in ten were moved at that second. At least
    /// two of them were made at another one and note no group before, if they are entries. These lie in different
    /// groups or all in the root group: a user moves into one group at a time. What was made or moved later says
    /// nothing against it.
    /// </remarks>
    internal static DateTime? Find(
        IReadOnlyList<GroupPlace> groups,
        IEnumerable<EntryPlace> entries,
        CancellationToken cancel
    )
    {
        List<Item> items =
        [
            .. groups
                .Skip(1)
                .Until(cancel)
                .Select(place => new Item(place.Group.Times, place.Parent!, IsGroup: true)),
            .. entries
                .Until(cancel)
                .Select(place => new Item(place.Entry.Times, place.Parent, IsGroup: false)
                {
                    HasOrigin = (place.Entry.PreviousParentGroup ?? Guid.Empty) != Guid.Empty,
                }),
        ];
        // Sorted, not in a table by time: a file can choose times that slow one down.
        items.Sort((one, two) => Nullable.Compare(one.Moved, two.Moved));
        cancel.ThrowIfCancellationRequested();

        DateTime? found = null;
        var (earlierGroups, earlierEntries) = (0, 0);
        for (var start = 0; start < items.Count; )
        {
            var end = start + 1;
            while (end < items.Count && items[end].Moved == items[start].Moved)
            {
                end++;
            }
            var same = items[start..end];
            cancel.ThrowIfCancellationRequested();
            var groupCount = same.Count(item => item.IsGroup);
            var entryCount = same.Count - groupCount;
            if (
                items[start].Moved is { } time
                && IsMost(groupCount, earlierGroups)
                && IsMost(entryCount, earlierEntries)
                && IsOfNoUser(same, groups[0])
            )
            {
                // It has far more items than one found before.
                found = time;
            }
            earlierGroups += groupCount;
            earlierEntries += entryCount;
            start = end;
        }
        return found;
    }

    private static bool IsMost(int count, int earlier) =>
        (long)earlier * Share <= (long)earlier + count;

    /// <summary>Whether no user can have moved these at the same second.</summary>
    private static bool IsOfNoUser(List<Item> items, GroupPlace root)
    {
        // What was made at that second was not moved at all. Programs that note where an entry was do not sweep.
        var older = items.FindAll(item => item.Made != item.Moved && !item.HasOrigin);
        return older.Count > 1
            && (older[0].Parent == root || older.Exists(item => item.Parent != older[0].Parent));
    }

    private sealed record Item(KdbxTimes? Times, GroupPlace Parent, bool IsGroup)
    {
        internal DateTime? Moved { get; } = MergeTime.Seconds(Times?.LocationChanged);

        internal DateTime? Made { get; } = MergeTime.Seconds(Times?.Created);

        internal bool HasOrigin { get; init; }
    }
}
