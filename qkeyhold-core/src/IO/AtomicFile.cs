using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.IO;

/// <summary>Replaces a file as a whole, so a reader or a crash never meets half of it.</summary>
public static class AtomicFile
{
    /// <summary>
    /// Writes the text to a temporary file in the same folder, then renames it over the target.
    /// </summary>
    /// <param name="path">The file; its folder is created when missing.</param>
    /// <param name="text">The new content, written as UTF-8.</param>
    /// <param name="os">Creates the folder and file for the user's account only.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    public static void Write(string path, string text, OsTraits os)
    {
        os.CreateOwnerOnlyFolder(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{RandomNumberGenerator.GetHexString(16, lowercase: true)}.tmp";
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
        };
        // Outside the block that deletes: a file that was there already is not ours.
        var stream = os.OpenOwnerOnly(temporary, options);
        try
        {
            using (stream)
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(flushToDisk: true);
            }
            os.MoveFile(temporary, path, OsTraits.Patience);
        }
        finally
        {
            os.DeleteFile(temporary, OsTraits.Patience);
        }
    }
}
