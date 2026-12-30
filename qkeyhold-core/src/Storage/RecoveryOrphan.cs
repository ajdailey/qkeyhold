namespace QKeyhold.Core.Storage;

/// <summary>A recovery file that no session of this process has. Another process can have it.</summary>
public sealed class RecoveryOrphan
{
    internal RecoveryOrphan(string id, DateTime written, IReadOnlyList<string> parts)
    {
        (Id, Written, Parts) = (id, written, parts);
    }

    /// <summary>When it was written, in UTC.</summary>
    public DateTime Written { get; }

    /// <summary>The random part of its names.</summary>
    internal string Id { get; }

    /// <summary>The names of what writes left that were killed.</summary>
    internal IReadOnlyList<string> Parts { get; }
}

/// <summary>What is in the folder of the recovery files.</summary>
/// <param name="Files">The newest first.</param>
/// <param name="IsReadable">
/// False when the folder could not be read or asked for, a file has its name, or a portable program is away. True
/// without a folder, as before the first edit.
/// </param>
public sealed record RecoveryOrphans(IReadOnlyList<RecoveryOrphan> Files, bool IsReadable)
{
    /// <summary>Those that a session of this process had at the look.</summary>
    internal IReadOnlyList<RecoveryOrphan> Held { get; init; } = [];
}
