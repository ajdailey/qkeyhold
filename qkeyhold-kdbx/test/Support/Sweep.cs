using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>What a client that dates all moves by the opening does to a file.</summary>
internal static class Sweep
{
    /// <summary>
    /// Opens and saves: every entry, and every group but the root group, was moved now. Entries lose the group
    /// before.
    /// </summary>
    internal static void Run(KdbxDatabase database, DateTime now)
    {
        foreach (var group in database.Root.Group.WithGroups())
        {
            if (group != database.Root.Group)
            {
                group.Times!.LocationChanged = now;
            }
            foreach (var entry in group.Entries)
            {
                (entry.Times!.LocationChanged, entry.PreviousParentGroup) = (now, null);
            }
        }
    }
}
