namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Finds the time of the last action that both versions have. What was done before it in one of them was most
/// likely known to the other, also when a <see cref="MoveSweep"/> took the time of it away there.
/// </summary>
internal static class SharedPast
{
    /// <summary>Compares the groups, entries and notes of deletions that both versions have.</summary>
    /// <param name="open">The open database.</param>
    /// <param name="other">The other version.</param>
    /// <param name="end">Later times do not count: they are of a clock that was ahead.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>A whole second, or null when they have nothing in common.</returns>
    internal static DateTime? Find(
        SideIndex open,
        SideIndex other,
        DateTime end,
        CancellationToken cancel
    )
    {
        DateTime? last = null;
        foreach (var group in open.GroupOrder.Until(cancel))
        {
            if (other.Groups.TryGetValue(group.Id, out var same))
            {
                var (one, two) = (group.Group.Times, same.Group.Times);
                Note(one?.Created, two?.Created);
                Note(one?.Modified, two?.Modified);
            }
        }
        foreach (var (id, entry) in open.Entries.Until(cancel))
        {
            if (other.Entries.TryGetValue(id, out var same))
            {
                var (one, two) = (entry.Entry, same.Entry);
                Note(one.Times?.Created, two.Times?.Created);
                // One of the two can have been changed since.
                foreach (var version in one.WithVersions())
                {
                    Note(version.Times?.Modified, two.Times?.Modified);
                }
                foreach (var version in two.WithVersions())
                {
                    Note(version.Times?.Modified, one.Times?.Modified);
                }
            }
        }
        foreach (var id in open.Deleted.Until(cancel))
        {
            if (other.HasNote(id))
            {
                Note(open.DeletedAt(id), other.DeletedAt(id));
            }
        }
        return last;

        void Note(DateTime? one, DateTime? two)
        {
            if (
                one is not null
                && MergeTime.Compare(one, two) == 0
                && MergeTime.Compare(one, end) <= 0
            )
            {
                last = MergeTime.Seconds(MergeTime.Latest(last, one));
            }
        }
    }
}
