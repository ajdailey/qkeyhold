using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx;

/// <summary>Collects why a database can only be read, each reason once.</summary>
internal sealed class Findings
{
    private readonly SortedSet<ReadOnlyReason> _reasons = [];

    internal IReadOnlyList<ReadOnlyReason> Reasons => [.. _reasons];

    internal void Add(ReadOnlyReason reason) => _reasons.Add(reason);
}
