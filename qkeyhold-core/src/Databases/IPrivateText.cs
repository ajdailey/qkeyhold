namespace QKeyhold.Core.Databases;

/// <summary>
/// A title, user name, address or note in the memory of its open database. It has no copy of its own, and
/// the end of the database clears it. Any thread may read it.
/// </summary>
public interface IPrivateText
{
    /// <summary>The most characters the text can have; it can have fewer.</summary>
    int Length { get; }

    /// <summary>
    /// Copies the start of the text, as much as there is room for. A pair of surrogates stays together, so
    /// one character of the room can be left although the text goes on.
    /// </summary>
    /// <param name="target">Receives the characters as they are stored; the caller clears it.</param>
    /// <returns>The number of characters.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    int CopyTo(Span<char> target);
}
