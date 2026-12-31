using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Copies the values of another database into the pool of this one, so that the other can be cleared. The
/// first step can fail and changes no object; the second puts the copies into the objects of the plan.
/// </summary>
/// <param name="merged">The content; it shares no object with either database.</param>
/// <param name="pool">Gets the values.</param>
internal sealed class ModelImport(KdbxDatabase merged, SecretPool pool)
{
    private readonly Dictionary<SecretValue, SecretValue> _copies = [];

    /// <summary>Counts what <see cref="Copy"/> takes, without taking it.</summary>
    internal void Count(Budget budget)
    {
        var count = new PoolCount(budget);
        HashSet<SecretValue> seen = [];
        Visit(
            value =>
            {
                if (!value.IsOf(pool) && seen.Add(value))
                {
                    count.Take(value.Length);
                }
                return value;
            },
            budget.CheckCancel
        );
    }

    /// <summary>Copies the values. An exception leaves them in the pool, for its undo.</summary>
    internal void Copy(CancellationToken cancel)
    {
        using var buffer = new SecretBuffer();
        SecretRead<int> read = bytes =>
        {
            bytes.CopyTo(buffer.GetSpan(bytes.Length));
            buffer.Advance(bytes.Length);
            return 0;
        };
        Visit(
            value =>
            {
                cancel.ThrowIfCancellationRequested();
                if (!value.IsOf(pool) && !_copies.ContainsKey(value))
                {
                    value.Read(read);
                    _copies.Add(value, pool.Take(buffer, value.IsProtected));
                }
                return value;
            },
            cancel.ThrowIfCancellationRequested
        );
    }

    /// <summary>Puts the copies in place.</summary>
    internal void Replace() => Visit(value => value.IsOf(pool) ? value : _copies[value], () => { });

    /// <summary>Gives every value to a function and stores what it returns.</summary>
    /// <param name="map">The function.</param>
    /// <param name="ask">Asks for a cancel, also at items without a value.</param>
    private void Visit(Func<SecretValue, SecretValue> map, Action ask)
    {
        var meta = merged.Meta;
        merged.MapInnerFields(map);
        Nodes(map, merged, meta, meta.MemoryProtection, merged.Root, merged.Root.DeletedObjects);
        Nodes(map, meta.CustomIcons);
        foreach (var note in merged.Root.DeletedObjects?.ItemList ?? [])
        {
            ask();
            Nodes(map, note);
        }
        foreach (var icon in meta.CustomIcons?.ItemList ?? [])
        {
            ask();
            Nodes(map, icon);
            icon.Data = icon.Data is null ? null : map(icon.Data);
        }
        Data(map, meta.CustomData);
        foreach (var group in merged.Root.Group.WithGroups())
        {
            ask();
            Nodes(map, group, group.Times);
            Data(map, group.CustomData);
            foreach (var entry in group.EntryList.SelectMany(entry => entry.WithVersions()))
            {
                ask();
                Entry(map, entry);
            }
        }
    }

    private static void Entry(Func<SecretValue, SecretValue> map, KdbxEntry entry)
    {
        Nodes(map, entry, entry.Times, entry.AutoType, entry.History);
        foreach (var window in entry.AutoType?.WindowList ?? [])
        {
            Nodes(map, window);
        }
        foreach (var field in entry.FieldList)
        {
            Nodes(map, field);
            field.Value = field.Value is null ? null : map(field.Value);
        }
        foreach (var attachment in entry.AttachmentList)
        {
            Nodes(map, attachment);
            attachment.Content = attachment.Content is null ? null : map(attachment.Content);
        }
        Data(map, entry.CustomData);
    }

    private static void Data(Func<SecretValue, SecretValue> map, KdbxList<KdbxCustomData>? data)
    {
        Nodes(map, data);
        foreach (var item in data?.ItemList ?? [])
        {
            Nodes(map, item);
            item.Value = item.Value is null ? null : map(item.Value);
        }
    }

    private static void Nodes(
        Func<SecretValue, SecretValue> map,
        params ReadOnlySpan<KdbxNode?> nodes
    )
    {
        foreach (var node in nodes)
        {
            if (node?.UnknownElements is not { Count: > 0 } elements)
            {
                continue;
            }
            List<UnknownElement> mapped = [.. elements.Select(element => Map(map, element))];
            if (!mapped.SequenceEqual(elements, ReferenceEqualityComparer.Instance))
            {
                node.SetUnknown(mapped);
            }
        }
    }

    /// <summary>Returns the same element when none of its values is another one.</summary>
    private static UnknownElement Map(Func<SecretValue, SecretValue> map, UnknownElement element)
    {
        var changed = false;
        List<UnknownContent> parts = new(element.Content.Count);
        foreach (var part in element.Content)
        {
            var (text, below) = (
                part.Text is null ? null : map(part.Text),
                part.Element is null ? null : Map(map, part.Element)
            );
            var isSame = ReferenceEquals(text, part.Text) && ReferenceEquals(below, part.Element);
            changed |= !isSame;
            parts.Add(isSame ? part : new UnknownContent(text, below));
        }
        return changed ? element with { Content = parts } : element;
    }
}
