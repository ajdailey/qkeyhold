using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// The number of elements inside each other that a part of the model takes in the document, itself
/// included. The times of an item count when it has none too, because an edit adds them.
/// </summary>
internal static class ModelDepth
{
    /// <summary>The times of an entry or a group, with the element of one time.</summary>
    private const int Times = 2;

    /// <summary>An entry with its history.</summary>
    internal static int Of(KdbxEntry entry) =>
        entry.History is { } history
            ? Math.Max(OfContent(entry), 1 + Of(history, Most(history.ItemList, Of)))
            : OfContent(entry);

    /// <summary>An entry without its history.</summary>
    internal static int OfContent(KdbxEntry entry) =>
        Of(
            entry,
            Math.Max(
                Math.Max(
                    Of(entry.Times),
                    entry.AutoType is { } autoType
                        ? Of(autoType, Math.Max(1, Most(autoType.WindowList, each => Of(each, 1))))
                        : 0
                ),
                Math.Max(
                    Of(entry.CustomData),
                    Math.Max(
                        Most(entry.FieldList, each => Of(each, 1)),
                        Most(entry.AttachmentList, each => Of(each, 1))
                    )
                )
            )
        );

    /// <summary>A group with everything in it.</summary>
    internal static int Of(KdbxGroup group) =>
        Math.Max(
            OfContent(group),
            1 + Math.Max(Most(group.EntryList, Of), Most(group.GroupList, Of))
        );

    /// <summary>A group without its entries and groups.</summary>
    internal static int OfContent(KdbxGroup group) =>
        Of(group, Math.Max(Of(group.Times), Of(group.CustomData)));

    private static int Of(KdbxTimes? times) => times is null ? Times : Of(times, 1);

    private static int Of(KdbxList<KdbxCustomData>? data) =>
        data is null ? 0 : Of(data, Most(data.ItemList, each => Of(each, 1)));

    /// <summary>An element with its unknown children and the deepest of the others.</summary>
    private static int Of(KdbxNode node, int known) =>
        1 + Math.Max(known, Most(node.UnknownElements, Of));

    private static int Of(UnknownElement element) =>
        1 + Most(element.Content, part => part.Element is { } below ? Of(below) : 0);

    private static int Most<T>(IReadOnlyList<T> list, Func<T, int> depth) =>
        list.Count == 0 ? 0 : list.Max(depth);
}
