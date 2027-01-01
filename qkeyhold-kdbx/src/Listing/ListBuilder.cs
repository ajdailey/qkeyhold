using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Listing;

/// <summary>Lists the groups and entries of a database that no edit changes meanwhile.</summary>
/// <remarks>Its work and memory grow with the number of groups and entries, not with their depth.</remarks>
internal static class ListBuilder
{
    /// <summary>The names of the fields every entry has.</summary>
    internal const string TitleField = "Title";

    /// <inheritdoc cref="TitleField"/>
    internal const string UserNameField = "UserName";

    /// <inheritdoc cref="TitleField"/>
    internal const string PasswordField = "Password";

    /// <inheritdoc cref="TitleField"/>
    internal const string AddressField = "URL";

    /// <inheritdoc cref="TitleField"/>
    internal const string NotesField = "Notes";

    /// <summary>Whether a name is one of those above.</summary>
    internal static bool IsStandard(string? name) =>
        name is TitleField or UserNameField or PasswordField or AddressField or NotesField;

    internal static KdbxList Build(KdbxDatabase database, CancellationToken cancel)
    {
        var places = Walk(database.Root.Group, cancel);
        var first = new int[places.Count + 1];
        var end = new int[places.Count];
        for (var i = 0; i < places.Count; i++)
        {
            first[i + 1] = first[i] + places[i].Group.EntryList.Count;
            end[i] = i + 1;
        }
        // Each group comes before those in it, so backwards the end of a group is known before its parent's.
        for (var i = places.Count - 1; i > 0; i--)
        {
            var parent = places[i].Parent;
            end[parent] = Math.Max(end[parent], end[i]);
        }
        var bin = new RecycleBin(database).Group;
        var binPlace = bin is null ? -1 : places.FindIndex(place => place.Group == bin);
        var groups = new GroupItem[places.Count];
        var entries = new EntryItem[first[^1]];
        var sources = new KdbxEntry[entries.Length];
        for (var i = 0; i < groups.Length; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var hasBin = binPlace > i && binPlace < end[i];
            var inBin = hasBin ? first[end[binPlace]] - first[binPlace] : 0;
            groups[i] = Group(places[i], i, end[i], first, i == binPlace, inBin);
            var at = first[i];
            foreach (var entry in places[i].Group.EntryList)
            {
                cancel.ThrowIfCancellationRequested();
                sources[at] = entry;
                entries[at] = Entry(entry, at, i);
                at++;
            }
        }
        return new KdbxList(
            database,
            groups,
            entries,
            sources,
            binPlace < 0 ? null : groups[binPlace]
        );
    }

    private static List<Place> Walk(KdbxGroup root, CancellationToken cancel)
    {
        var places = new List<Place>();
        var open = new Stack<Place>([new Place(root, -1, 0)]);
        while (open.TryPop(out var place))
        {
            cancel.ThrowIfCancellationRequested();
            var index = places.Count;
            places.Add(place);
            for (var i = place.Group.GroupList.Count - 1; i >= 0; i--)
            {
                open.Push(new Place(place.Group.GroupList[i], index, place.Level + 1));
            }
        }
        return places;
    }

    private static GroupItem Group(
        Place place,
        int index,
        int end,
        int[] first,
        bool isBin,
        int inBin
    )
    {
        var group = place.Group;
        return new GroupItem
        {
            Index = index,
            Id = group.Id,
            Parent = place.Parent,
            Level = place.Level,
            End = end,
            FirstEntry = first[index],
            EndEntry = first[end],
            Count = first[end] - first[index] - inBin,
            Name = group.Name ?? "",
            Icon = group.Icon,
            OwnIcon = Own(group.CustomIcon),
            Expiry = Expiry(group.Times),
            IsBin = isBin,
            IsExpanded = group.IsExpanded == true,
        };
    }

    private static EntryItem Entry(KdbxEntry entry, int index, int group)
    {
        SecretValue? title = null;
        SecretValue? userName = null;
        SecretValue? address = null;
        foreach (var field in entry.FieldList)
        {
            // Of two fields with one name the first counts.
            switch (field.Key)
            {
                case TitleField:
                    title ??= field.Value;
                    break;
                case UserNameField:
                    userName ??= field.Value;
                    break;
                case AddressField:
                    address ??= field.Value;
                    break;
            }
        }
        return new EntryItem
        {
            Index = index,
            Id = entry.Id,
            Group = group,
            // Without titles nobody finds an entry, so the mark does not hide them.
            Title = title,
            UserName = Open(userName),
            Address = Open(address),
            Hidden = Hides(userName, HiddenParts.UserName) | Hides(address, HiddenParts.Address),
            Changed = entry.Times?.Modified,
            Expiry = Expiry(entry.Times),
            Tags = entry.Tags,
            Icon = entry.Icon,
            OwnIcon = Own(entry.CustomIcon),
            Attachments = entry.AttachmentList.Count,
        };
    }

    /// <summary>A value to show without a question, or null.</summary>
    internal static SecretValue? Open(SecretValue? value) =>
        value is { IsProtected: false } ? value : null;

    private static HiddenParts Hides(SecretValue? value, HiddenParts part) =>
        value is { IsProtected: true } ? part : HiddenParts.None;

    private static DateTime? Expiry(KdbxTimes? times) =>
        times is { Expires: true } ? times.Expiry : null;

    /// <summary>Some programs write zeros for no icon.</summary>
    private static Guid? Own(Guid? icon) => icon == Guid.Empty ? null : icon;

    /// <summary>A group with its place in the tree.</summary>
    private readonly record struct Place(KdbxGroup Group, int Parent, int Level);
}
