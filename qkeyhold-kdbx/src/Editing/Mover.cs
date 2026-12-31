using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// Moves entries and groups, and notes where they were. The caller has checked that the target has
/// room below it.
/// </summary>
/// <param name="database">The database.</param>
internal sealed class Mover(KdbxDatabase database)
{
    private readonly GroupTree _tree = new(database);
    private readonly RecycleBin _bin = new(database);

    /// <summary>Puts an entry behind the others of a group.</summary>
    /// <returns>True, for the operation that moves.</returns>
    internal bool Move(KdbxEntry entry, KdbxGroup parent, KdbxGroup target, DateTime now)
    {
        database.Counter.CheckMove(parent, target);
        parent.EntryList.Remove(entry);
        target.EntryList.Add(entry);
        if (parent == target)
        {
            return true;
        }
        entry.PreviousParentGroup = parent.Id;
        SetMoved(entry.Times ??= new KdbxTimes(), now);
        return true;
    }

    /// <summary>Puts a group behind the others of a group.</summary>
    /// <returns>True, for the operation that moves.</returns>
    internal bool Move(KdbxGroup group, KdbxGroup parent, KdbxGroup target, DateTime now)
    {
        database.Counter.CheckMove(parent, target);
        parent.GroupList.Remove(group);
        target.GroupList.Add(group);
        if (parent == target)
        {
            return true;
        }
        group.PreviousParentGroup = parent.Id;
        SetMoved(group.Times ??= new KdbxTimes(), now);
        return true;
    }

    /// <summary>The group with this number, or the root group when it is gone or in the bin.</summary>
    internal KdbxGroup Origin(Guid? id) =>
        id is { } known && _tree.FindGroup(known) is { } group && !_bin.Holds(group)
            ? group
            : database.Root.Group;

    /// <summary>
    /// Dates a move after the last one. That can lie ahead when another device has a wrong clock, and a merge
    /// would undo each throw and each restore with an earlier time.
    /// </summary>
    private static void SetMoved(KdbxTimes times, DateTime now) =>
        times.LocationChanged =
            times.LocationChanged is { } last && last >= now ? Clock.Next(last) : now;
}
