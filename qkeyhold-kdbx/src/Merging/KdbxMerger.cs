using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>Merges two versions of a KDBX database. The module README has the rules.</summary>
public sealed class KdbxMerger : IDatabaseMerger
{
    private readonly KdbxLimits _limits;

    /// <summary>Creates a merger.</summary>
    public KdbxMerger()
        : this(new KdbxLimits()) { }

    /// <summary>Creates a merger with other limits, for tests.</summary>
    /// <param name="limits">The limits of the reader that is to open the result.</param>
    internal KdbxMerger(KdbxLimits limits) => _limits = limits;

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">One of the two is no KDBX database, or both are one.</exception>
    public MergePlanResult Plan(
        IOpenDatabase database,
        IOpenDatabase other,
        CancellationToken cancel
    )
    {
        if (database is not KdbxDatabase open)
        {
            throw new ArgumentException("No KDBX database.", nameof(database));
        }
        if (other is not KdbxDatabase second || second == open)
        {
            throw new ArgumentException("No other KDBX database.", nameof(other));
        }
        if (open.ReadOnlyReasons.Count > 0)
        {
            return new MergePlanResult.Refused(MergeRefusal.ReadOnly);
        }
        if (second.ReadOnlyReasons.Count > 0)
        {
            return new MergePlanResult.Refused(MergeRefusal.OtherReadOnly);
        }
        try
        {
#pragma warning disable CA2000 // The receiver disposes it.
            var plan = new MergePlanner(open, second, _limits, cancel).Run();
#pragma warning restore CA2000
            return plan is null
                ? new MergePlanResult.Refused(MergeRefusal.InUse)
                : new MergePlanResult.Planned(plan);
        }
        catch (MergeRefusedException e)
        {
            return new MergePlanResult.Refused(e.Reason);
        }
        catch (KdbxException e) when (e.Error == DatabaseError.TooLarge)
        {
            return new MergePlanResult.Refused(MergeRefusal.TooLarge);
        }
        catch (OutOfMemoryException)
        {
            return new MergePlanResult.Refused(MergeRefusal.NotEnoughMemory);
        }
    }
}
