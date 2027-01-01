using System.Globalization;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Browse;

/// <summary>
/// Sorts entries as the user's language does. Call it on a worker: 100,000 entries take a part of a second.
/// </summary>
internal static class EntrySorter
{
    /// <summary>The characters of a text that count. Entries that differ behind them stay in file order.</summary>
    internal const int TextLength = 128;

    /// <summary>The most bytes of a key. Its first part tells the letters apart, the next accents.</summary>
    internal const int KeyLength = 512;

    /// <summary>One character can take many bytes, as a ligature of a whole phrase does.</summary>
    private const int _scratch = 32 << 10;

    /// <summary>Returns the places of the entries in an order.</summary>
    /// <param name="entries">The entries.</param>
    /// <param name="order">The order; entries that are equal in it stay in the order of the file.</param>
    /// <param name="culture">The user's language.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    internal static int[] Sort(
        IReadOnlyList<EntryItem> entries,
        EntryOrder order,
        CultureInfo culture,
        CancellationToken cancel
    )
    {
        var places = new int[entries.Count];
        for (var i = 0; i < places.Length; i++)
        {
            places[i] = i;
        }
        var sign = order.IsDescending ? -1 : 1;
        if (order.Column == EntryColumn.Changed)
        {
            var times = entries.Select(entry => entry.Changed?.Ticks ?? -1).ToArray();
            Sort(
                places,
                (left, right) =>
                    Compare(
                        times[left] < 0,
                        times[right] < 0,
                        sign * times[left].CompareTo(times[right])
                    ),
                cancel
            );
            return places;
        }
        using var keys = new SortKeys(entries.Count);
        Fill(keys, entries, order.Column, culture.CompareInfo, cancel);
        Sort(
            places,
            (left, right) =>
                Compare(keys.IsEmpty(left), keys.IsEmpty(right), sign * keys.Compare(left, right)),
            cancel
        );
        return places;
    }

    /// <summary>What has no value comes last in both directions.</summary>
    private static int Compare(bool isLeftEmpty, bool isRightEmpty, int byValue) =>
        isLeftEmpty == isRightEmpty ? byValue
        : isLeftEmpty ? 1
        : -1;

    private static void Sort(int[] places, Comparison<int> compare, CancellationToken cancel)
    {
        var comparisons = 0;
        try
        {
            Array.Sort(places, (left, right) =>
            {
                if ((++comparisons & 0xFFF) == 0)
                {
                    cancel.ThrowIfCancellationRequested();
                }
                var result = compare(left, right);
                return result != 0 ? result : left.CompareTo(right);
            });
        }
        catch (InvalidOperationException e) when (e.InnerException is OperationCanceledException)
        {
            // What the sort makes of an exception in a comparison.
            throw new OperationCanceledException(cancel);
        }
    }

    private static void Fill(
        SortKeys keys,
        IReadOnlyList<EntryItem> entries,
        EntryColumn column,
        CompareInfo compare,
        CancellationToken cancel
    )
    {
        // An address can have a name and password before its computer.
        using var text = new SecretCharacters(EntryTexts.RowLength);
        using var key = new SecretBytes(_scratch);
        for (var i = 0; i < entries.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var cell = EntryTexts.CopyCell(entries[i], column, text.Span);
            keys.Set(i, Key(cell[..Math.Min(cell.Length, TextLength)], key.Span, compare));
        }
    }

    private static ReadOnlySpan<byte> Key(
        ReadOnlySpan<char> text,
        Span<byte> target,
        CompareInfo compare
    )
    {
        while (!text.IsEmpty)
        {
            try
            {
                var length = compare.GetSortKey(text, target, CompareOptions.IgnoreCase);
                return target[..Math.Min(length, KeyLength)];
            }
            catch (ArgumentException)
            {
                // The key has no room. The start of the text decides.
                text = text[..(text.Length / 2)];
            }
        }
        return [];
    }
}
