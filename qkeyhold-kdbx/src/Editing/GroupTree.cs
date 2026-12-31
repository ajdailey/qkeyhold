using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>Finds places among the groups of a database and checks new ones.</summary>
/// <param name="database">The database, whose root group a merge replaces.</param>
internal sealed class GroupTree(KdbxDatabase database)
{
    /// <summary>
    /// The most groups inside each other after an edit. The reader takes 256 elements, and this leaves an
    /// entry with its history room below its group.
    /// </summary>
    internal const int MostLevels = 200;

    private static readonly int _mostElements = new KdbxLimits().Depth;

    private KdbxGroup Root => database.Root.Group;

    /// <summary>Checks that a group can go into another one.</summary>
    internal void CheckMove(KdbxGroup group, KdbxGroup target)
    {
        if (group.WithGroups().Contains(target))
        {
            throw new EditException(EditError.InsideItself);
        }
        CheckRoom(Level(target), group);
    }

    /// <summary>Checks that a group with its content fits below one of a level.</summary>
    internal static void CheckRoom(int level, KdbxGroup group)
    {
        if (level + Height(group) > MostLevels)
        {
            throw new EditException(EditError.TooDeep);
        }
        CheckDepth(level, ModelDepth.Of(group));
    }

    /// <summary>Checks that the document has room for an item, so that a save can be opened again.</summary>
    /// <param name="level">The level of the group it is in.</param>
    /// <param name="depth">Its <see cref="ModelDepth"/>.</param>
    internal static void CheckDepth(int level, int depth)
    {
        // The root group is the third element, and its content comes below it.
        if (level + 2 + depth > _mostElements)
        {
            throw new EditException(EditError.TooDeep);
        }
    }

    /// <summary>Checks that a new group fits below a parent.</summary>
    internal void CheckLevel(KdbxGroup parent)
    {
        if (Level(parent) + 1 > MostLevels)
        {
            throw new EditException(EditError.TooDeep);
        }
    }

    /// <summary>Returns the group with an identity, or null.</summary>
    internal KdbxGroup? FindGroup(Guid id) =>
        id == Guid.Empty ? null : Root.WithGroups().FirstOrDefault(group => group.Id == id);

    /// <summary>Returns the group an entry is in; a version of an entry is in none.</summary>
    internal KdbxGroup Parent(KdbxEntry entry) =>
        Root.WithGroups().FirstOrDefault(group => group.EntryList.Contains(entry))
        ?? throw new EditException(EditError.NotFound);

    /// <summary>Returns the parent of a group, which the root group does not have.</summary>
    internal KdbxGroup Parent(KdbxGroup group) =>
        group == Root
            ? throw new EditException(EditError.RootGroup)
            : Root.WithGroups().FirstOrDefault(each => each.GroupList.Contains(group))
                ?? throw new EditException(EditError.NotFound);

    /// <summary>The number of groups from the root to a group, both included.</summary>
    internal int Level(KdbxGroup group)
    {
        var level = 1;
        for (var each = group; each != Root; each = Parent(each))
        {
            level++;
        }
        return level;
    }

    /// <summary>The most groups inside each other from a group on, itself included.</summary>
    private static int Height(KdbxGroup group) =>
        1 + (group.GroupList.Count == 0 ? 0 : group.GroupList.Max(Height));
}
