namespace QKeyhold.Kdbx.IO;

/// <summary>Counts expanded bytes, which ends a file that expands without end.</summary>
/// <param name="source">The expanded data, which stays the caller's.</param>
/// <param name="budget">What is left.</param>
internal sealed class BudgetStream(Stream source, Budget budget) : ReadOnlyStream
{
    public override int Read(Span<byte> buffer)
    {
        var count = source.Read(buffer);
        budget.SpendBytes(count);
        return count;
    }
}
