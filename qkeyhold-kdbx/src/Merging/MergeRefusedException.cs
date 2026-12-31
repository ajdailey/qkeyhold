using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.Merging;

/// <summary>Ends a plan that cannot be made.</summary>
/// <param name="reason">Why.</param>
internal sealed class MergeRefusedException(MergeRefusal reason) : Exception(reason.ToString())
{
    internal MergeRefusal Reason { get; } = reason;
}
