using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Orders what is in a group of the result. The format has no time for the order, so that of the open database
/// stays, and what comes from the other version stands behind the one it stood behind there.
/// </summary>
internal static class ChildOrder
{
    /// <summary>Orders the items.</summary>
    /// <param name="items">What is in the group.</param>
    /// <param name="id">Gives the UUID of an item.</param>
    /// <param name="open">The UUIDs in the group of the open database, in their order.</param>
    /// <param name="other">Those in the group of the other version.</param>
    /// <param name="ids">Compares them.</param>
    /// <param name="cancel">Ends the work.</param>
    internal static List<T> Merge<T>(
        IReadOnlyList<T> items,
        Func<T, Guid> id,
        IEnumerable<Guid> open,
        IEnumerable<Guid> other,
        IdComparer ids,
        CancellationToken cancel
    )
    {
        var left = items.Until(cancel).ToDictionary(id, ids);
        List<T> first = [];
        foreach (var each in open.Until(cancel))
        {
            if (left.Remove(each, out var item))
            {
                first.Add(item);
            }
        }
        var placed = first.Until(cancel).Select(id).ToHashSet(ids);
        List<T> start = [];
        Dictionary<Guid, List<T>> behind = new(ids);
        var run = start;
        foreach (var each in other.Until(cancel))
        {
            if (placed.Contains(each))
            {
                behind.TryAdd(each, []);
                run = behind[each];
            }
            else if (left.Remove(each, out var item))
            {
                run.Add(item);
            }
        }
        List<T> result = [.. start];
        foreach (var item in first.Until(cancel))
        {
            result.Add(item);
            result.AddRange(behind.GetValueOrDefault(id(item)) ?? []);
        }
        // What a circle or a second recycle bin brought here stood in neither.
        result.AddRange(items.Until(cancel).Where(item => left.ContainsKey(id(item))));
        return result;
    }

    /// <summary>Whether what both versions have in a group stands in another order.</summary>
    internal static bool Differs(
        IEnumerable<Guid> open,
        IEnumerable<Guid> other,
        IdComparer ids,
        CancellationToken cancel
    )
    {
        var own = open.Until(cancel).ToHashSet(ids);
        List<Guid> others = [.. other.Until(cancel).Where(own.Contains)];
        var both = others.Until(cancel).ToHashSet(ids);
        return !open.Until(cancel).Where(both.Contains).SequenceEqual(others);
    }
}
