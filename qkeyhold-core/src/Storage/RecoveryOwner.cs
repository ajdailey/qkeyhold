namespace QKeyhold.Core.Storage;

/// <summary>The session that has a recovery file or offers it. It leads to no key.</summary>
internal sealed class RecoveryOwner
{
    private volatile bool _hasEnded;

    /// <summary>
    /// Whether the session has ended. Its file is free soon, or when a write that hangs in the drive is over.
    /// </summary>
    internal bool HasEnded => _hasEnded;

    /// <summary>Notes the end of the session.</summary>
    internal void End() => _hasEnded = true;
}
