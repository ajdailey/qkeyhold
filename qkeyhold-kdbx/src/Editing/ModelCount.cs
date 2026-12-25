using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>What a part of the model adds to the document, for the limits the writer counts.</summary>
/// <param name="Groups">The groups.</param>
/// <param name="Entries">The entries and their versions.</param>
/// <param name="Attachments">The attachments of all of them.</param>
/// <param name="Unknown">The elements this program does not know, at any depth.</param>
/// <param name="Elements">All elements, those of the other counts included.</param>
internal readonly record struct ModelCount(
    long Groups,
    long Entries,
    long Attachments,
    long Unknown,
    long Elements
)
{
    public static ModelCount operator +(ModelCount a, ModelCount b) =>
        new(
            a.Groups + b.Groups,
            a.Entries + b.Entries,
            a.Attachments + b.Attachments,
            a.Unknown + b.Unknown,
            a.Elements + b.Elements
        );

    public static ModelCount operator -(ModelCount a, ModelCount b) =>
        new(
            a.Groups - b.Groups,
            a.Entries - b.Entries,
            a.Attachments - b.Attachments,
            a.Unknown - b.Unknown,
            a.Elements - b.Elements
        );

    /// <summary>Elements the program knows and that are in no other count.</summary>
    internal static ModelCount OfElements(long count) => new(0, 0, 0, 0, count);

    /// <summary>The whole document.</summary>
    internal static ModelCount Of(KdbxDatabase database) =>
        Node(database)
        + Of(database.Meta)
        + Node(database.Root)
        + Of(database.Root.Group)
        + List(database.Root.DeletedObjects, each =>
            Node(each, Some(each.Id) + Some(each.DeletionTime))
        );

    /// <summary>A group with everything in it.</summary>
    internal static ModelCount Of(KdbxGroup group) =>
        OfContent(group) + Sum(group.EntryList, Of) + Sum(group.GroupList, Of);

    /// <summary>A group without its entries and groups.</summary>
    internal static ModelCount OfContent(KdbxGroup group) =>
        new ModelCount(1, 0, 0, 0, 0)
        + Node(
            group,
            Some(group.Id)
                + Some(group.Name)
                + Some(group.Notes)
                + Some(group.Icon)
                + Some(group.CustomIcon)
                + Some(group.IsExpanded)
                + Some(group.DefaultAutoTypeSequence)
                + Some(group.EnableAutoType)
                + Some(group.EnableSearching)
                + Some(group.LastTopVisibleEntry)
                + Some(group.PreviousParentGroup)
                + Some(group.Tags)
        )
        + Of(group.Times)
        + List(group.CustomData, Of);

    /// <summary>An entry with its history.</summary>
    internal static ModelCount Of(KdbxEntry entry) => OfContent(entry) + List(entry.History, Of);

    /// <summary>An entry without its history.</summary>
    internal static ModelCount OfContent(KdbxEntry entry) =>
        new ModelCount(0, 1, entry.AttachmentList.Count, 0, 0)
        + Node(
            entry,
            Some(entry.Id)
                + Some(entry.Icon)
                + Some(entry.CustomIcon)
                + Some(entry.ForegroundColor)
                + Some(entry.BackgroundColor)
                + Some(entry.OverrideUrl)
                + Some(entry.QualityCheck)
                + Some(entry.Tags)
                + Some(entry.PreviousParentGroup)
        )
        + Of(entry.Times)
        + Sum(entry.FieldList, each => Node(each, Some(each.Key) + Some(each.Value)))
        + Sum(entry.AttachmentList, each => Node(each, Some(each.Name) + Some(each.Content)))
        + Of(entry.AutoType)
        + List(entry.CustomData, Of);

    /// <summary>What a <see cref="DatabaseDraft"/> changes.</summary>
    internal static ModelCount OfShared(KdbxMeta meta) =>
        OfElements(
            Some(meta.DatabaseName)
                + Some(meta.DatabaseNameChanged)
                + Some(meta.DatabaseDescription)
                + Some(meta.DatabaseDescriptionChanged)
        )
        + List(meta.CustomIcons, each =>
            Node(
                each,
                Some(each.Id) + Some(each.Data) + Some(each.Name) + Some(each.LastModificationTime)
            )
        )
        + List(meta.CustomData, Of);

    private static ModelCount Of(KdbxMeta meta) =>
        OfShared(meta)
        + Node(
            meta,
            // The writer always names this program.
            1
                + Some(meta.SettingsChanged)
                + Some(meta.DefaultUserName)
                + Some(meta.DefaultUserNameChanged)
                + Some(meta.MaintenanceHistoryDays)
                + Some(meta.Color)
                + Some(meta.MasterKeyChanged)
                + Some(meta.MasterKeyChangeRec)
                + Some(meta.MasterKeyChangeForce)
                + Some(meta.MasterKeyChangeForceOnce)
                + Some(meta.RecycleBinEnabled)
                + Some(meta.RecycleBin)
                + Some(meta.RecycleBinChanged)
                + Some(meta.EntryTemplatesGroup)
                + Some(meta.EntryTemplatesGroupChanged)
                + Some(meta.HistoryMaxItems)
                + Some(meta.HistoryMaxSize)
                + Some(meta.LastSelectedGroup)
                + Some(meta.LastTopVisibleGroup)
        )
        + (
            meta.MemoryProtection is { } protection
                ? Node(
                    protection,
                    Some(protection.Title)
                        + Some(protection.UserName)
                        + Some(protection.Password)
                        + Some(protection.Url)
                        + Some(protection.Notes)
                )
                : default
        );

    private static ModelCount Of(KdbxTimes? times) =>
        times is null
            ? default
            : Node(
                times,
                Some(times.Created)
                    + Some(times.Modified)
                    + Some(times.Accessed)
                    + Some(times.Expiry)
                    + Some(times.Expires)
                    + Some(times.UsageCount)
                    + Some(times.LocationChanged)
            );

    private static ModelCount Of(KdbxAutoType? autoType) =>
        autoType is null
            ? default
            : Node(
                autoType,
                Some(autoType.Enabled) + Some(autoType.Obfuscation) + Some(autoType.DefaultSequence)
            )
                + Sum(autoType.WindowList, each =>
                    Node(each, Some(each.Window) + Some(each.Sequence))
                );

    private static ModelCount Of(KdbxCustomData item) =>
        Node(item, Some(item.Key) + Some(item.Value) + Some(item.LastModificationTime));

    private static ModelCount Of(UnknownElement element) =>
        new ModelCount(0, 0, 0, 1, 1)
        + Sum(element.Content, part => part.Element is { } below ? Of(below) : default);

    private static ModelCount List<T>(KdbxList<T>? list, Func<T, ModelCount> count) =>
        list is null ? default : Node(list) + Sum(list.ItemList, count);

    /// <summary>An element with its unknown children and a number of simple ones.</summary>
    private static ModelCount Node(KdbxNode node, int simple = 0) =>
        OfElements(1 + simple) + Sum(node.UnknownElements, Of);

    private static ModelCount Sum<T>(IReadOnlyList<T> items, Func<T, ModelCount> count)
    {
        var sum = default(ModelCount);
        for (var i = 0; i < items.Count; i++)
        {
            sum += count(items[i]);
        }
        return sum;
    }

    /// <summary>One for a property the file has.</summary>
    private static int Some<T>(T? value) => value is null ? 0 : 1;
}
