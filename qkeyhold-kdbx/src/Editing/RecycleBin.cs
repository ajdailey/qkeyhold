using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>Finds and creates the recycle bin.</summary>
/// <param name="database">Names it.</param>
internal sealed class RecycleBin(KdbxDatabase database)
{
    /// <summary>The standard icon of a recycle bin.</summary>
    private const int Icon = 43;

    private KdbxGroup Root => database.Root.Group;

    /// <summary>Whether deleted items go to a bin.</summary>
    internal bool IsUsed => database.Meta.RecycleBinEnabled != false;

    /// <summary>
    /// The bin, or null when there is none. A file can name a missing group, the root group or one of two
    /// groups with the same identity: none of them is a bin, because emptying it would delete what nobody
    /// threw away.
    /// </summary>
    internal KdbxGroup? Group
    {
        get
        {
            if (database.Meta.RecycleBin is not { } id || id == Guid.Empty)
            {
                return null;
            }
            KdbxGroup[] named = [.. Root.WithGroups().Where(group => group.Id == id).Take(2)];
            return named is [var group] && group != Root ? group : null;
        }
    }

    /// <summary>Whether a group is the bin or anywhere in it.</summary>
    internal bool Holds(KdbxGroup group) => Group?.WithGroups().Contains(group) == true;

    /// <summary>Adds a bin to the root group.</summary>
    internal KdbxGroup Add(string name, DateTime now)
    {
        Draft.CheckText(database, name);
        var bin = DatabaseFactory.NewGroup(name, now);
        bin.Icon = Icon;
        bin.EnableAutoType = KdbxInherited.No;
        bin.EnableSearching = KdbxInherited.No;
        database.Pool.Budget.Retain(ModelSize.Of(bin) + ModelSize.Of(bin.Times!));
        // With the three elements in the settings and those of the move that follows.
        database.Counter.Check(ModelCount.Of(bin) + ModelCount.OfElements(3) + ModelCounter.Moved);
        Root.GroupList.Add(bin);
        database.Meta.RecycleBinEnabled = true;
        database.Meta.RecycleBin = bin.Id;
        database.Meta.RecycleBinChanged = now;
        return bin;
    }
}
