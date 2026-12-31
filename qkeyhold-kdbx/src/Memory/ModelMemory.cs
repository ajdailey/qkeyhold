using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Memory;

/// <summary>
/// The memory of the objects and texts of a whole database as <see cref="ModelSize"/> counts it, without its
/// values, which stay in the pool.
/// </summary>
internal static class ModelMemory
{
    internal static long Of(KdbxDatabase database, CancellationToken cancel)
    {
        var meta = database.Meta;
        var size =
            Node(database)
            + Node(meta)
            + Texts(meta.DatabaseName, meta.DatabaseDescription, meta.DefaultUserName, meta.Color)
            + List(meta.CustomIcons, icon => Node(icon) + Texts(icon.Name))
            + List(meta.CustomData, Item)
            + Node(database.Root)
            + List(database.Root.DeletedObjects, Node);
        foreach (var group in database.Root.Group.WithGroups())
        {
            cancel.ThrowIfCancellationRequested();
            size +=
                Node(group)
                + Node(group.Times)
                + Texts(group.Name, group.Notes, group.DefaultAutoTypeSequence, group.Tags)
                + List(group.CustomData, Item)
                + group.EntryList.SelectMany(entry => entry.WithVersions()).Sum(Entry);
        }
        return size;
    }

    private static long Entry(KdbxEntry entry) =>
        Node(entry)
        + Node(entry.Times)
        + Texts(entry.ForegroundColor, entry.BackgroundColor, entry.OverrideUrl, entry.Tags)
        + entry.FieldList.Sum(field => Node(field) + Texts(field.Key))
        + entry.AttachmentList.Sum(attachment => Node(attachment) + Texts(attachment.Name))
        + Node(entry.AutoType)
        + Texts(entry.AutoType?.DefaultSequence)
        + (
            entry.AutoType?.WindowList.Sum(window =>
                Node(window) + Texts(window.Window, window.Sequence)
            )
            ?? 0
        )
        + List(entry.CustomData, Item)
        + Node(entry.History);

    private static long Item(KdbxCustomData item) => Node(item) + Texts(item.Key);

    private static long List<T>(KdbxList<T>? list, Func<T, long> size) =>
        list is null ? 0 : Node(list) + list.ItemList.Sum(size);

    private static long Node(KdbxNode? node) =>
        node is null ? 0 : ModelSize.Of(node) + node.UnknownElements.Sum(Unknown);

    private static long Unknown(UnknownElement element) =>
        ModelSize.Unknown
        + ModelSize.OfName(element.Name)
        + element.Attributes.Sum(each => ModelSize.OfAttribute(each.Name, each.Value))
        + element.Content.Sum(part =>
            ModelSize.UnknownPart + (part.Element is null ? 0 : Unknown(part.Element))
        );

    private static long Texts(params ReadOnlySpan<string?> texts)
    {
        var size = 0L;
        foreach (var text in texts)
        {
            size += text is null ? 0 : ModelSize.Of(text);
        }
        return size;
    }
}
