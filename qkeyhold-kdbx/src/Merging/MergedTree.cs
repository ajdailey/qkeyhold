using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>What the result says about the last move of an item.</summary>
/// <param name="Previous">The group it was in before.</param>
/// <param name="Time">When it was moved.</param>
/// <param name="IsSwept">Whether that is not known: the time is that of a <see cref="MoveSweep"/>.</param>
internal readonly record struct LastMove(Guid? Previous, DateTime? Time, bool IsSwept = false)
{
    /// <summary>
    /// Whether two of the same place say the same. A swept one says nothing. One without a group before says
    /// nothing about it: clients drop it when they save.
    /// </summary>
    internal bool IsSame(LastMove other) =>
        IsSwept
        || other.IsSwept
        || (
            MergeTime.Compare(Time, other.Time) == 0
            && (Previous is null || other.Previous is null || Previous == other.Previous)
        );
}

/// <summary>A group of the result, or one that the merge deletes.</summary>
/// <param name="id">Its UUID in the result.</param>
/// <param name="open">It in the open database, or null.</param>
/// <param name="other">It in the other version, or null.</param>
internal sealed class MergedGroup(Guid id, GroupPlace? open, GroupPlace? other)
{
    internal Guid Id => id;

    internal GroupPlace? Open => open;

    internal GroupPlace? Other => other;

    /// <summary>The group it is in, or null for the root group.</summary>
    internal MergedGroup? Parent { get; set; }

    /// <summary>The version whose place it has.</summary>
    internal MergeSide PlaceSide { get; set; }

    /// <summary>
    /// The move that says that it came out of the bin of one version, or null when no version threw it away.
    /// </summary>
    internal LastMove? Rescue { get; set; }

    /// <summary>Whether one version has it in its bin, and it stays outside because of a later action.</summary>
    internal bool IsRescued { get; set; }

    /// <summary>
    /// When it was put into a recycle bin of the other version because its own is none any more, or null.
    /// </summary>
    internal DateTime? Nested { get; set; }

    /// <summary>Whether the version without it deleted it later than anything happened to it.</summary>
    internal bool IsDoomed { get; init; }

    /// <summary>Whether the result has it: also a deleted one, for what is in it.</summary>
    internal bool IsAlive { get; set; }

    internal List<MergedGroup> Groups { get; } = [];

    internal List<MergedEntry> Entries { get; } = [];

    /// <summary>The group as the result has it, once it was merged.</summary>
    internal KdbxGroup Node { get; set; } = new();

    /// <summary>The names from the root group to this one in the result.</summary>
    internal IReadOnlyList<string> Path => [.. Parent?.Path ?? [], Node.Name ?? ""];

    internal GroupPlace? At(MergeSide side) => side == MergeSide.Open ? open : other;
}

/// <summary>An entry of the result, or one that the merge deletes.</summary>
/// <param name="Id">Its UUID.</param>
/// <param name="Open">It in the open database, or null.</param>
/// <param name="Other">It in the other version, or null.</param>
/// <param name="Parent">The group it is in.</param>
/// <param name="PlaceSide">The version whose place it has.</param>
/// <param name="IsAlive">Whether the result has it.</param>
internal sealed record MergedEntry(
    Guid Id,
    EntryPlace? Open,
    EntryPlace? Other,
    MergedGroup Parent,
    MergeSide PlaceSide,
    bool IsAlive
)
{
    /// <summary>As <see cref="MergedGroup.Rescue"/>.</summary>
    internal LastMove? Rescue { get; init; }

    internal EntryPlace? At(MergeSide side) => side == MergeSide.Open ? Open : Other;
}
