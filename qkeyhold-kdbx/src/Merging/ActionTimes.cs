using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Finds the last action on an item in one version, for the question whether the other one threw it away or
/// deleted it later. An action that both versions have does not count: a clock that was wrong can have
/// given it a time after the deletion.
/// </summary>
/// <param name="digest">Compares contents.</param>
internal sealed class ActionTimes(ContentDigest digest)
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
            return MergeTime.Action(entry.Times);
        }
        // As VersionMark.Covers, without a comparison of each with each.
        HashSet<VersionMark> known = [.. Marked(thrown.Entry)];
        known.UnionWith([.. known.Select(Bare)]);
        var changed = Marked(entry)
            .Where(version => !known.Contains(version))
            .Select(version => version.Modified)
            .DefaultIfEmpty()
            .Max();
        return MergeTime.Latest(changed, Moved(place, thrown));
    }

    /// <summary>The same for a group without what is in it.</summary>
    internal static DateTime? Last(GroupPlace place, GroupPlace? thrown)
    {
        var times = place.Group.Times;
        if (thrown is null)
        {
            return MergeTime.Action(times);
        }
        var changed =
            MergeTime.Compare(times?.Modified, thrown.Group.Times?.Modified) == 0
                ? null
                : times?.Modified;
        return MergeTime.Latest(changed, Moved(place, thrown));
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
            || IsLater(Moved(place, thrown), thrown.Entry.Times?.LocationChanged);
    }

    /// <summary>The same for a group without what is in it.</summary>
    internal static bool CanFollow(GroupPlace place, GroupPlace? thrown) =>
        thrown is null
        || IsLater(place.Group.Times?.Modified, thrown.Group.Times?.Modified)
        || IsLater(Moved(place, thrown), thrown.Group.Times?.LocationChanged);

    private static bool IsLater(DateTime? time, DateTime? other) =>
        MergeTime.Compare(time, other) > 0;

    private static VersionMark Bare(VersionMark version) => version with { Unknown = default };

    private static DateTime? Moved(EntryPlace place, EntryPlace thrown) =>
        Moved(
            (place.Parent, place.Entry.Times, place.Entry.PreviousParentGroup),
            (thrown.Parent, thrown.Entry.Times)
        );

    private static DateTime? Moved(GroupPlace place, GroupPlace thrown) =>
        Moved(
            (place.Parent, place.Group.Times, place.Group.PreviousParentGroup),
            (thrown.Parent, thrown.Group.Times)
        );

    /// <summary>
    /// When an item was moved last, or null when the version that threw it away has that too: it has the same
    /// place and time, or the item was never moved and has the time of its making. Any other move can have been
    /// made after the throw, also one back to where the item was.
    /// </summary>
    /// <param name="item">It in the other version.</param>
    /// <param name="thrown">It in the version that threw it, or a group around it, away.</param>
    private static DateTime? Moved(
        (GroupPlace? Parent, KdbxTimes? Times, Guid? Previous) item,
        (GroupPlace? Parent, KdbxTimes? Times) thrown
    )
    {
        var time = item.Times?.LocationChanged;
        if (MergeTime.Compare(time, thrown.Times?.LocationChanged) == 0)
        {
            // In another place it can be a rescue that an earlier merge wrote.
            return item.Parent?.Id == thrown.Parent?.Id ? null : time;
        }
        return WasNeverMoved(item.Times, item.Previous) ? null : time;
    }

    /// <summary>Whether an item is where it was made.</summary>
    internal static bool WasNeverMoved(KdbxTimes? times, Guid? previous) =>
        (previous ?? Guid.Empty) == Guid.Empty
        && MergeTime.Compare(times?.LocationChanged, times?.Created) == 0;

    /// <summary>The last action on a group or one around it, of those that the other version deleted.</summary>
    private DateTime? Carried(GroupPlace place, SideIndex without)
    {
        if (!_carried.TryGetValue(place, out var time))
        {
            // As deep as the reader allows.
            time = place.Parent is { } parent ? Carried(parent, without) : null;
            if (!without.Groups.ContainsKey(place.Id) && without.HasNote(place.Id))
            {
                time = MergeTime.Latest(time, MergeTime.Action(place.Group.Times));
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
