using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.IO;

/// <summary>
/// Replaces a file as a whole, so a reader or a crash never meets half of it. The new content goes to a temporary
/// file in the same folder, which is then renamed over the target. When that fails or is canceled, the target
/// stays as it was and the temporary file goes. Only the user's account may read the result, also when others
/// could read the target, unless the caller names the access of the folder.
/// </summary>
public static class AtomicFile
{
    /// <summary>Writes a text that only the user's account may read.</summary>
    /// <param name="path">The file; its folder is created when missing.</param>
    /// <param name="text">The new content, written as UTF-8.</param>
    /// <param name="os">Creates the folder and the file.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    public static void Write(string path, string text, OsTraits os)
    {
        os.CreateOwnerOnlyFolder(Path.GetDirectoryName(path)!);
        Write(path, stream => Write(stream, Encoding.UTF8.GetBytes(text)), os, default);
    }

    /// <summary>Only around our own write, so that a fault of a caller keeps its name.</summary>
    private static void Write(Stream stream, byte[] content)
    {
        try
        {
            stream.Write(content);
        }
        catch (ArgumentOutOfRangeException e)
        {
            // What .NET throws when the system limits the size of a file.
            throw new IOException("The file is larger than the system allows.", e);
        }
    }

    /// <summary>
    /// Has a file written that only the user's account may read. At the size limit of the account the stream
    /// throws an <see cref="ArgumentOutOfRangeException"/>, which passes through too.
    /// </summary>
    /// <param name="path">The file, in a folder that exists.</param>
    /// <param name="write">Writes the content; what it throws passes through.</param>
    /// <param name="os">Creates the file.</param>
    /// <param name="stop">Looked at once more before the rename.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled.</exception>
    public static void Write(
        string path,
        Action<Stream> write,
        OsTraits os,
        CancellationToken stop
    ) => Write(path, write, null, null, os, stop);

    /// <summary>The same for a content that is worth more than its name.</summary>
    /// <param name="path">The file, in a folder that exists.</param>
    /// <param name="write">Writes the content; what it throws passes through.</param>
    /// <param name="mayReplace">
    /// Asked right before the rename. False counts as a rename that failed. Null for always.
    /// </param>
    /// <param name="rescue">
    /// Gets the path of the whole and flushed content when it cannot get the name of the file. True when it
    /// has given it another one; the write counts as done then.
    /// </param>
    /// <param name="os">Creates the file.</param>
    /// <param name="stop">Looked at once more before the rename.</param>
    internal static void Write(
        string path,
        Action<Stream> write,
        Func<bool>? mayReplace,
        Func<string, bool>? rescue,
        OsTraits os,
        CancellationToken stop
    ) =>
        Replace(
            path,
            temporary =>
                os.OpenOwnerOnly(
                    temporary,
                    new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        // Else a write that fails is repeated by the dispose.
                        BufferSize = 0,
                    }
                ),
            write,
            temporary => os.KeepHidden(path, temporary),
            mayReplace,
            rescue,
            os,
            stop
        );

    /// <summary>
    /// Has a file written with the access <see cref="OsTraits.CreateWithFolderAccess"/> gives, for what the user
    /// saves in a folder of their choice. Never use it for a file of the program or for a secret.
    /// </summary>
    /// <param name="path">The file, in a folder that exists.</param>
    /// <param name="write">Writes the content; what it throws passes through.</param>
    /// <param name="os">Creates the file.</param>
    /// <param name="stop">Looked at once more before the rename.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled.</exception>
    public static void WriteWithFolderAccess(
        string path,
        Action<Stream> write,
        OsTraits os,
        CancellationToken stop
    ) =>
        Replace(
            path,
            temporary => os.CreateWithFolderAccess(temporary, path),
            write,
            _ => { },
            null,
            null,
            os,
            stop
        );

    private static void Replace(
        string path,
        Func<string, FileStream> create,
        Action<Stream> write,
        Action<string> finish,
        Func<bool>? mayReplace,
        Func<string, bool>? rescue,
        OsTraits os,
        CancellationToken stop
    )
    {
        var temporary = $"{path}.{RandomNumberGenerator.GetHexString(16, lowercase: true)}.tmp";
        // Outside the block that deletes: a file that was there already is not ours.
        var stream = create(temporary);
        try
        {
            using (stream)
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            finish(temporary);
            stop.ThrowIfCancellationRequested();
            try
            {
                if (mayReplace?.Invoke() == false)
                {
                    throw new IOException("The file is another one now.");
                }
                os.MoveFile(temporary, path, OsTraits.Patience);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (rescue?.Invoke(temporary) != true)
                {
                    throw;
                }
            }
        }
        finally
        {
            os.DeleteFile(temporary, OsTraits.Patience);
        }
    }
}
