using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>What a client that dates all moves and the settings by the opening does to a file.</summary>
internal static class Sweep
{
    /// <summary>
    /// Opens and saves: every entry, and every group but the root group, was moved now, and in KDBX 4 the settings
    /// were changed now. Entries lose the group before.
    /// </summary>
    internal static void Run(KdbxDatabase database, DateTime now)
    {
        if (database.Header.Major >= 4)
        {
            database.Meta.SettingsChanged = now;
        }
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
