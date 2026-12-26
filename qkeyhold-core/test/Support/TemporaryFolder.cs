using QKeyhold.Core.IO;

namespace QKeyhold.Testing;

/// <summary>A folder deleted with its contents after the test.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    /// <summary>
    /// Without links, as the program sees it: on macOS the folder for temporary files is behind one.
    /// </summary>
    internal string Path { get; } =
        SafePath.FollowLinks(Directory.CreateTempSubdirectory("qkeyhold-test-").FullName);

    /// <summary>
    /// Deletes the folder. On Windows this fails while the test left a file open, which is a
    /// defect to fix, so nothing is retried or swallowed.
    /// </summary>
    public void Dispose() => Directory.Delete(Path, recursive: true);

    internal string File(params string[] names) => System.IO.Path.Combine([Path, .. names]);
}
