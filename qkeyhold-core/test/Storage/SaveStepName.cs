using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>The steps, public for the names of the cases.</summary>
public enum SaveStepName
{
    Created = SaveStep.Created,
    Written = SaveStep.Written,
    Flushed = SaveStep.Flushed,
    Checked = SaveStep.Checked,
    Closed = SaveStep.Closed,
    Compared = SaveStep.Compared,
    BackedUp = SaveStep.BackedUp,
    RightsCopied = SaveStep.RightsCopied,
    Protected = SaveStep.Protected,
    ComparedAgain = SaveStep.ComparedAgain,
    Moved = SaveStep.Moved,
    Pruned = SaveStep.Pruned,
}
