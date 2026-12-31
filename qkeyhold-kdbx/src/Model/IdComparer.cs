using System.Runtime.InteropServices;

namespace QKeyhold.Kdbx.Model;

/// <summary>
/// Compares UUIDs in a table. Whoever made a file chose them, and the hash code of
/// <see cref="Guid"/> has no secret: many UUIDs with one code would make every search as long as the table.
/// Here the code starts at random in each process.
/// </summary>
internal sealed class IdComparer : IEqualityComparer<Guid>
{
    /// <summary>The comparisons made so far, for tests: many of them show many equal hash codes.</summary>
    internal long Comparisons { get; private set; }

    /// <summary>Gets the number of each comparison before it is made, for tests.</summary>
    internal Action<long>? Before { get; set; }

    public bool Equals(Guid x, Guid y)
    {
        Comparisons++;
        Before?.Invoke(Comparisons);
        return x == y;
    }

    public int GetHashCode(Guid obj)
    {
        Span<char> characters = stackalloc char[8];
        obj.TryWriteBytes(MemoryMarshal.AsBytes(characters));
        // That of a text has a random key.
        return string.GetHashCode(characters);
    }
}
