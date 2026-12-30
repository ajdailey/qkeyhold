using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.IO;

/// <summary>
/// Turns a path the user wrote, in the settings, on the command line or in the environment, into a
/// full path once, before its first use.
/// </summary>
public static class ConfiguredPath
{
    /// <summary>Resolves the path and checks what it leads to.</summary>
    /// <remarks>
    /// The user may name any place, also through links and on a network share. A missing variable
    /// or <c>~</c> is not expanded. On Linux and macOS a pipe, socket or device passes as a file;
    /// <see cref="OsTraits.OpenExisting"/> refuses it. What the path leads to can change after the call.
    /// </remarks>
    /// <param name="value">The path as written.</param>
    /// <param name="folder">The full path a relative value starts from.</param>
    /// <param name="kind">What it must lead to.</param>
    /// <param name="os">Tells which names are plain ones.</param>
    /// <returns>The full path, without a separator at its end.</returns>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    /// <exception cref="IOException">
    /// The value is empty, names a device or a stream, or leads to the other kind.
    /// </exception>
    public static string Resolve(string value, string folder, PathKind kind, OsTraits os)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Contains('\0'))
        {
            throw new IOException("The path is empty or holds a null character.");
        }
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value, folder));
        var root = Path.GetPathRoot(path)!;
        // Windows paths that skip the checks of the file system, or lead to a device.
        if (
            root.StartsWith(@"\\.\", StringComparison.Ordinal)
            || root.StartsWith(@"\\?\", StringComparison.Ordinal)
            || root.StartsWith(@"\??\", StringComparison.Ordinal)
            || path[root.Length..]
                .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries)
                .Any(part => !os.IsFileName(part))
        )
        {
            throw new IOException("The path names a device, a stream or an invalid file name.");
        }
        if (kind != PathKind.Unseen)
        {
            Check(path, kind);
        }
        return path;
    }

    private static void Check(string path, PathKind kind)
    {
        var isFolder = Directory.Exists(path);
        var isFile = !isFolder && File.Exists(path);
        switch (kind)
        {
            case PathKind.File or PathKind.FileOrMissing when isFolder:
                throw new IOException("The path leads to a folder, not a file.");
            case PathKind.Folder or PathKind.FolderOrMissing when isFile:
                throw new IOException("The path leads to a file, not a folder.");
            case PathKind.File when !isFile:
                throw new FileNotFoundException("The file does not exist.");
            case PathKind.Folder when !isFolder:
                throw new DirectoryNotFoundException("The folder does not exist.");
        }
    }
}
