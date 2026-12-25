namespace QKeyhold.Core.Storage;

/// <summary>A step of a save that has just ended, for tests that fail or interfere there.</summary>
internal enum SaveStep
{
    /// <summary>The temporary file exists and is empty.</summary>
    Created,

    /// <summary>It holds the new version.</summary>
    Written,

    /// <summary>It is flushed to the drive.</summary>
    Flushed,

    /// <summary>It was read back and compared.</summary>
    Checked,

    /// <summary>It is closed.</summary>
    Closed,

    /// <summary>The old version was read and is the one the new version is based on.</summary>
    Compared,

    /// <summary>The backup exists.</summary>
    BackedUp,

    /// <summary>The new version has the access rights of the old one.</summary>
    RightsCopied,

    /// <summary>The temporary file has the name it keeps when the move goes wrong.</summary>
    Protected,

    /// <summary>The old version was read and compared once more. The move follows.</summary>
    ComparedAgain,

    /// <summary>The new version is in place.</summary>
    Moved,

    /// <summary>The old backups are gone.</summary>
    Pruned,
}
