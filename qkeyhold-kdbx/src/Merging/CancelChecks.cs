namespace QKeyhold.Kdbx.Merging;

/// <summary>Has a cancel heard in a loop over what a file holds, which can be very long.</summary>
internal static class CancelChecks
{
    /// <summary>Gives the items and asks for a cancel before each.</summary>
    internal static IEnumerable<T> Until<T>(this IEnumerable<T> items, CancellationToken cancel)
    {
        foreach (var item in items)
        {
            cancel.ThrowIfCancellationRequested();
            yield return item;
        }
    }
}
