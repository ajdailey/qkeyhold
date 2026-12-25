namespace QKeyhold.Core.IO;

/// <summary>What a path from the user's settings must lead to.</summary>
public enum PathKind
{
    /// <summary>A file that exists.</summary>
    File,

    /// <summary>A file, or nothing yet.</summary>
    FileOrMissing,

    /// <summary>A folder that exists.</summary>
    Folder,

    /// <summary>A folder, or nothing yet.</summary>
    FolderOrMissing,
}
