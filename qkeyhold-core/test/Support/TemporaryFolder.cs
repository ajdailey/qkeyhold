namespace QKeyhold.Testing;

/// <summary>A folder deleted with its contents after the test.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    internal string Path { get; } = Directory.CreateTempSubdirectory("qkeyhold-test-").FullName;

    /// <summary>
    /// Deletes the folder. On Windows this fails while the test left a file open, which is a
    /// defect to fix, so nothing is retried or swallowed.
    /// </summary>
    public void Dispose() => Directory.Delete(Path, recursive: true);

    internal string File(params string[] names) => System.IO.Path.Combine([Path, .. names]);
}
