using System.Text;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// Copies parts of the model. A copy has objects of its own and shares the values, which never
/// change.
/// </summary>
internal static class ModelCopy
{
    /// <summary>Copies everything of an entry but its history.</summary>
    /// <param name="from">The entry.</param>
    /// <param name="to">Receives the content in place of its own; keeps its history.</param>
    internal static void Copy(KdbxEntry from, KdbxEntry to)
    {
        to.Id = from.Id;
        to.Icon = from.Icon;
        to.CustomIcon = from.CustomIcon;
        to.ForegroundColor = from.ForegroundColor;
        to.BackgroundColor = from.BackgroundColor;
        to.OverrideUrl = from.OverrideUrl;
        to.QualityCheck = from.QualityCheck;
        to.Tags = from.Tags;
        to.PreviousParentGroup = from.PreviousParentGroup;
        to.Times = Copy(from.Times);
        to.AutoType = Copy(from.AutoType);
        to.CustomData = Copy(from.CustomData);
        to.ShareUnknown(from);
        Replace(
            to.FieldList,
            from.FieldList.Select(field =>
                WithUnknown(field, new KdbxField { Key = field.Key, Value = field.Value })
            )
        );
        Replace(
            to.AttachmentList,
            from.AttachmentList.Select(attachment =>
                WithUnknown(
                    attachment,
                    new KdbxAttachment
                    {
                        Name = attachment.Name,
                        Reference = attachment.Reference,
                        Content = attachment.Content,
                    }
                )
            )
        );
    }

    /// <summary>Copies everything of a group but its entries and groups.</summary>
    /// <param name="from">The group.</param>
    /// <param name="to">Receives the content in place of its own.</param>
    internal static void Copy(KdbxGroup from, KdbxGroup to)
    {
        to.Id = from.Id;
        to.Name = from.Name;
        to.Notes = from.Notes;
        to.Icon = from.Icon;
        to.CustomIcon = from.CustomIcon;
        to.Times = Copy(from.Times);
        to.IsExpanded = from.IsExpanded;
        to.DefaultAutoTypeSequence = from.DefaultAutoTypeSequence;
        to.EnableAutoType = from.EnableAutoType;
        to.EnableSearching = from.EnableSearching;
        to.LastTopVisibleEntry = from.LastTopVisibleEntry;
        to.PreviousParentGroup = from.PreviousParentGroup;
        to.Tags = from.Tags;
        to.CustomData = Copy(from.CustomData);
        to.ShareUnknown(from);
    }

    /// <summary>
    /// Copies what a <see cref="DatabaseDraft"/> changes. The unknown elements stay with the original.
    /// </summary>
    internal static void Copy(KdbxMeta from, KdbxMeta to)
    {
        to.DatabaseName = from.DatabaseName;
        to.DatabaseDescription = from.DatabaseDescription;
        to.CustomData = Copy(from.CustomData);
        to.CustomIcons = Copy(from.CustomIcons, icon => new KdbxIcon
        {
            Id = icon.Id,
            Data = icon.Data,
            Name = icon.Name,
            LastModificationTime = icon.LastModificationTime,
        });
    }

    /// <summary>The memory of an entry with its history, as <see cref="ModelSize"/> counts it.</summary>
    internal static long Memory(KdbxEntry entry) =>
        ModelSize.Of(entry)
        + (entry.Times is null ? 0 : ModelSize.Of(entry.Times))
        + (entry.AutoType is null ? 0 : ModelSize.Of(entry.AutoType))
        + (entry.AutoType?.WindowList.Sum(window => ModelSize.Of(window)) ?? 0)
        + (entry.CustomData?.ItemList.Sum(item => ModelSize.Of(item)) ?? 0)
        + entry.FieldList.Sum(field => ModelSize.Of(field))
        + entry.AttachmentList.Sum(attachment => ModelSize.Of(attachment))
        + (entry.History?.ItemList.Sum(Memory) ?? 0);

    /// <summary>
    /// The size of a version for the limit of the history: names, texts, values and attachments in
    /// UTF-8, with those of the versions inside it.
    /// </summary>
    internal static long Size(KdbxEntry version) =>
        version.FieldList.Sum(field => Size(field.Key) + (field.Value?.Length ?? 0L))
        + version.AttachmentList.Sum(each => Size(each.Name) + (each.Content?.Length ?? 0L))
        + (
            version.CustomData?.ItemList.Sum(item => Size(item.Key) + (item.Value?.Length ?? 0L))
            ?? 0
        )
        + (
            version.AutoType?.WindowList.Sum(window => Size(window.Window) + Size(window.Sequence))
            ?? 0
        )
        + Size(version.AutoType?.DefaultSequence)
        + Size(version.OverrideUrl)
        + Size(version.Tags)
        + (version.History?.ItemList.Sum(Size) ?? 0);

    private static long Size(string? text) => text is null ? 0 : Encoding.UTF8.GetByteCount(text);

    private static KdbxTimes? Copy(KdbxTimes? times) =>
        times is null
            ? null
            : WithUnknown(
                times,
                new KdbxTimes
                {
                    Created = times.Created,
                    Modified = times.Modified,
                    Accessed = times.Accessed,
                    Expiry = times.Expiry,
                    Expires = times.Expires,
                    UsageCount = times.UsageCount,
                    LocationChanged = times.LocationChanged,
                }
            );

    private static KdbxAutoType? Copy(KdbxAutoType? autoType)
    {
        if (autoType is null)
        {
            return null;
        }
        var copy = new KdbxAutoType
        {
            Enabled = autoType.Enabled,
            Obfuscation = autoType.Obfuscation,
            DefaultSequence = autoType.DefaultSequence,
        };
        copy.WindowList.AddRange(
            autoType.WindowList.Select(window =>
                WithUnknown(
                    window,
                    new KdbxAutoTypeWindow { Window = window.Window, Sequence = window.Sequence }
                )
            )
        );
        return WithUnknown(autoType, copy);
    }

    private static KdbxList<KdbxCustomData>? Copy(KdbxList<KdbxCustomData>? data) =>
        Copy(data, item => new KdbxCustomData
        {
            Key = item.Key,
            Value = item.Value,
            LastModificationTime = item.LastModificationTime,
        });

    /// <summary>Copies a list with its unknown elements and those of its items.</summary>
    /// <param name="list">The list or null.</param>
    /// <param name="copy">Copies the rest of an item.</param>
    internal static KdbxList<T>? Copy<T>(KdbxList<T>? list, Func<T, T> copy)
        where T : KdbxNode
    {
        if (list is null)
        {
            return null;
        }
        var result = new KdbxList<T>();
        result.ItemList.AddRange(list.ItemList.Select(item => WithUnknown(item, copy(item))));
        return WithUnknown(list, result);
    }

    /// <summary>Gives a copy the unknown elements of its original.</summary>
    private static T WithUnknown<T>(T from, T copy)
        where T : KdbxNode
    {
        copy.ShareUnknown(from);
        return copy;
    }

    private static void Replace<T>(List<T> list, IEnumerable<T> items)
    {
        T[] copy = [.. items];
        list.Clear();
        list.AddRange(copy);
    }
}
