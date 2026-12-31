using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Finds the last action on an item in one version, for the question whether the other one threw it away or
/// deleted it later. An action that both versions have does not count: a clock that was wrong can have
/// given it a time after the deletion.
/// </summary>
/// <param name="digest">Compares contents.</param>
/// <param name="moves">Knows the last moves.</param>
internal sealed class ActionTimes(ContentDigest digest, LastMoves moves)
{
    private readonly Dictionary<GroupPlace, DateTime?> _carried = [];

    /// <summary>
    /// The last action on something that only one version has: also one on a group around it, as a restore
    /// from the recycle bin or another name, if the other version deleted that group too.
    /// </summary>
    /// <param name="own">The last action on the item itself, or null when that is not known.</param>
    /// <param name="around">The group it is in.</param>
    /// <param name="without">The version that does not have it.</param>
    internal DateTime? Last(DateTime? own, GroupPlace? around, SideIndex without) =>
        own is null || around is null ? own : MergeTime.Latest(own, Carried(around, without));

    /// <summary>The last action on an entry that the version which threw it away does not have.</summary>
    /// <param name="place">The entry.</param>
    /// <param name="thrown">It in the version that threw it away, or null.</param>
    internal DateTime? Last(EntryPlace place, EntryPlace? thrown)
    {
        var entry = place.Entry;
        if (thrown is null)
        {
            return place.Parent.Side.Action(entry.Times);
        }
        // As VersionMark.Covers, without a comparison of each with each.
        HashSet<VersionMark> known = [.. Marked(thrown.Entry)];
        known.UnionWith([.. known.Select(Bare)]);
        var changed = Marked(entry)
            .Where(version => !known.Contains(version))
            .Select(version => version.Modified)
            .DefaultIfEmpty()
            .Max();
        return MergeTime.Latest(changed, moves.Unheard(moves.At(place), moves.At(thrown)));
    }

    /// <summary>The same for a group without what is in it.</summary>
    internal DateTime? Last(GroupPlace place, GroupPlace? thrown)
    {
        var times = place.Group.Times;
        if (thrown is null)
        {
            return place.Side.Action(times);
        }
        var changed =
            MergeTime.Compare(times?.Modified, thrown.Group.Times?.Modified) == 0
                ? null
                : times?.Modified;
        return MergeTime.Latest(changed, moves.Unheard(moves.At(place), moves.At(thrown)));
    }

    /// <summary>
    /// Whether something was done to an entry that can have come after a throw whose own time is not known.
    /// </summary>
    /// <param name="place">The entry.</param>
    /// <param name="thrown">It in the version that threw it away, or null.</param>
    internal bool CanFollow(EntryPlace place, EntryPlace? thrown)
    {
        if (thrown is null)
        {
            return true;
        }
        // Without unknown content, which other programs drop when they save.
        HashSet<VersionMark> known = [.. Marked(thrown.Entry).Select(Bare)];
        VersionMark[] own = [.. Marked(place.Entry).Select(Bare)];
        // With no version in common, a limit can have dropped the present one from the other history.
        return !known.Contains(own[0])
                && (
                    own.Any(known.Contains)
                    || IsLater(place.Entry.Times?.Modified, thrown.Entry.Times?.Modified)
                )
            || IsMovedLater(moves.At(place), moves.At(thrown));
    }

    /// <summary>The same for a group without what is in it.</summary>
    internal bool CanFollow(GroupPlace place, GroupPlace? thrown) =>
        thrown is null
        || IsLater(place.Group.Times?.Modified, thrown.Group.Times?.Modified)
        || IsMovedLater(moves.At(place), moves.At(thrown));

    private bool IsMovedLater(Placed item, Placed thrown) =>
        moves.Unheard(item, thrown) is { } time && (thrown.IsSwept || IsLater(time, thrown.Moved));

    private static bool IsLater(DateTime? time, DateTime? other) =>
        MergeTime.Compare(time, other) > 0;

    private static VersionMark Bare(VersionMark version) => version with { Unknown = default };

    /// <summary>The last action on a group or one around it, of those that the other version deleted.</summary>
    private DateTime? Carried(GroupPlace place, SideIndex without)
    {
        if (!_carried.TryGetValue(place, out var time))
        {
            // As deep as the reader allows.
            time = place.Parent is { } parent ? Carried(parent, without) : null;
            if (!without.Groups.ContainsKey(place.Id) && without.HasNote(place.Id))
            {
                time = MergeTime.Latest(time, place.Side.Action(place.Group.Times));
            }
            _carried.Add(place, time);
        }
        return time;
    }

    /// <summary>The present version and the earlier ones.</summary>
    private IEnumerable<VersionMark> Marked(KdbxEntry entry) =>
        (entry.History?.ItemList ?? [])
            .Select(version => digest.Version(version, hasHistory: true))
            .Prepend(digest.Version(entry, hasHistory: false));
}
