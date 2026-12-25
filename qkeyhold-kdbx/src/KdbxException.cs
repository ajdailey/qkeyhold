using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx;

/// <summary>Ends the reading of a file; <see cref="KdbxReader"/> turns it into a result.</summary>
/// <param name="error">Why the file cannot be opened.</param>
internal sealed class KdbxException(DatabaseError error) : Exception(error.ToString())
{
    internal DatabaseError Error { get; } = error;
}
