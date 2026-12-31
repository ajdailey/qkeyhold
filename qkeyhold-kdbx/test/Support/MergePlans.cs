using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>Short forms for the tests of the merge.</summary>
internal static class MergePlans
{
    /// <summary>Applies a plan with the key of the open database.</summary>
    internal static MergeOutcome Apply(
        this IMergePlan plan,
        Action adopt,
        CancellationToken cancel
    ) => plan.Apply(MergeSide.Open, isEdit: false, adopt, cancel);
}
