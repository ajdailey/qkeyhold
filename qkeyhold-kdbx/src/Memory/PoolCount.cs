namespace QKeyhold.Kdbx.Memory;

/// <summary>
/// Counts the memory a <see cref="SecretPool"/> takes for the same values in the same order, without
/// taking any.
/// </summary>
/// <param name="budget">Learns of it.</param>
internal sealed class PoolCount(Budget budget)
{
    private int _free;

    /// <summary>Counts a value.</summary>
    /// <param name="length">Its bytes.</param>
    internal void Take(int length)
    {
        budget.Retain(ModelSize.Value);
        var size = SecretPool.NewArray(length, _free);
        budget.Retain(size);
        if (size != length)
        {
            _free = (size == 0 ? _free : size) - length;
        }
    }
}
