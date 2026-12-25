using System.Diagnostics.CodeAnalysis;

namespace QKeyhold.Core.Util.Os;

/// <summary>What Linux and macOS share: file modes.</summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "OsTraits.Current creates these classes on Linux and macOS only."
)]
public abstract class UnixTraits : OsTraits
{
    private const UnixFileMode _file = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <inheritdoc/>
    public override bool IsFileName(string name) =>
        name is not ("" or "." or "..") && !name.AsSpan().ContainsAny('/', '\0');

    /// <summary>
    /// None: .NET takes an exclusive advisory lock only for this value, and only .NET programs
    /// honor the lock.
    /// </summary>
    public override FileShare SingleWriter => FileShare.None;

    /// <inheritdoc/>
    public override void MoveFile(string source, string target, TimeSpan patience) =>
        File.Move(source, target, overwrite: true);

    /// <inheritdoc/>
    public override void DeleteFile(string path, TimeSpan patience) => File.Delete(path);

    /// <inheritdoc/>
    public override void CreateOwnerOnlyFolder(string path) =>
        Directory.CreateDirectory(path, _file | UnixFileMode.UserExecute);

    /// <inheritdoc/>
    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
    {
        options.UnixCreateMode = _file;
        return new FileStream(path, options);
    }
}
