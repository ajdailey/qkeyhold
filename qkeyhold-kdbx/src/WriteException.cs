using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx;

/// <summary>Ends the writing of a file; <see cref="KdbxWriter"/> turns it into a result.</summary>
/// <param name="error">Why the file cannot be written.</param>
internal sealed class WriteException(WriteError error) : Exception(error.ToString())
{
    internal WriteError Error { get; } = error;
}
