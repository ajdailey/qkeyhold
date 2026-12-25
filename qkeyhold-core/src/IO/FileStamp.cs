namespace QKeyhold.Core.IO;

/// <summary>
/// Identifies the content of a file. Never make one of a file that holds a secret: the hash of a key
/// file, for example, can be the key itself.
/// </summary>
/// <param name="Length">The number of bytes.</param>
/// <param name="Written">When the file was written last, in UTC.</param>
/// <param name="Sha256">The hash of the content in hexadecimal digits.</param>
public sealed record FileStamp(long Length, DateTime Written, string Sha256)
{
    /// <summary>
    /// Compares the content only. The time says little: programs set it back, others touch a file they do
    /// not change, and it is too coarse to show two writes in a row.
    /// </summary>
    /// <param name="other">The other stamp.</param>
    public bool HasSameContent(FileStamp other) => (Length, Sha256) == (other.Length, other.Sha256);
}
