using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx;

/// <summary>
/// Finds the content that KDBX 4.0 does not have. The group an item was in before is not among it, as
/// in KeePass: a program that does not know it loses nothing else. KeePass looks at fewer places and
/// drops the switch for the quality in the history and the times in entries and groups; here
/// they raise the version and stay.
/// </summary>
internal static class VersionNeeds
{
    /// <summary>Returns each kind once, in the order of the enumeration.</summary>
    internal static IReadOnlyList<NewerContent> Of(KdbxDatabase database)
    {
        var found = new SortedSet<NewerContent>();
        foreach (var icon in database.Meta.CustomIcons?.ItemList ?? [])
        {
            if (icon is { Name.Length: > 0 } or { LastModificationTime: not null })
            {
                found.Add(NewerContent.IconDetails);
            }
        }
        Add(database.Meta.CustomData);
        foreach (var group in database.Root.Group.WithGroups())
        {
            if (group.Tags is { Length: > 0 })
            {
                found.Add(NewerContent.GroupTags);
            }
            Add(group.CustomData);
        }
        foreach (var entry in database.Root.Group.AllVersions())
        {
            if (entry.QualityCheck == false)
            {
                found.Add(NewerContent.QualityCheck);
            }
            Add(entry.CustomData);
        }
        return [.. found];

        void Add(KdbxList<KdbxCustomData>? data)
        {
            if (data?.ItemList.Exists(item => item.LastModificationTime is not null) == true)
            {
                found.Add(NewerContent.CustomDataTimes);
            }
        }
    }
}
