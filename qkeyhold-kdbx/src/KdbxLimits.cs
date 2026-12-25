using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx;

/// <summary>
/// The most the reader spends on one file. The module README gives the reasons for the values.
/// </summary>
internal sealed record KdbxLimits
{
    /// <summary>The bytes of all fields of the header.</summary>
    internal int HeaderBytes { get; init; } = 16 << 20;

    /// <summary>The items of a dictionary in the header.</summary>
    internal int DictionaryItems { get; init; } = 4096;

    /// <summary>
    /// The bytes after decryption and decompression, compressed attachments of KDBX 3.1 included.
    /// </summary>
    internal long ExpandedBytes { get; init; } = 512L << 20;

    /// <summary>
    /// The bytes the XML parser may take in one step: a tag with its attributes, or a text that
    /// becomes a string. It holds all of them in memory, several times their size.
    /// </summary>
    internal int StepBytes { get; init; } = 4 << 20;

    /// <summary>One block. Clients write 1 MiB, and the format allows 2 GiB.</summary>
    internal int BlockBytes { get; init; } = 256 << 20;

    /// <summary>The nesting of the document, unknown elements included.</summary>
    internal int Depth { get; init; } = 256;

    /// <summary>The elements of the document.</summary>
    internal int Elements { get; init; } = 10_000_000;

    /// <summary>Entries with their history, attachments, groups and unknown elements, each on its own.</summary>
    internal int Objects { get; init; } = 500_000;
}

/// <summary>Counts what one file has used of <see cref="KdbxLimits"/>.</summary>
/// <param name="limits">The limits.</param>
/// <param name="cancel">Asked with each step.</param>
internal sealed class Budget(KdbxLimits limits, CancellationToken cancel)
{
    private long _bytes = limits.ExpandedBytes;
    private int _elements = limits.Elements;

    /// <summary>What is left of a step, or null before the document.</summary>
    private int? _step;

    /// <summary>Counts expanded bytes.</summary>
    internal void SpendBytes(int count)
    {
        cancel.ThrowIfCancellationRequested();
        _bytes -= count;
        _step -= count;
        Check(_bytes >= 0 && (_step ?? 0) >= 0);
    }

    /// <summary>Starts a step of the XML parser.</summary>
    internal void StartStep() => _step = limits.StepBytes;

    /// <summary>Checks the size of a block before it is read.</summary>
    internal void CheckBlock(int size) => Check(size <= limits.BlockBytes);

    /// <summary>Counts an element.</summary>
    /// <param name="depth">Its nesting, 0 for the root.</param>
    internal void SpendElement(int depth)
    {
        cancel.ThrowIfCancellationRequested();
        StartStep();
        _elements--;
        Check(_elements >= 0 && depth < limits.Depth);
    }

    /// <summary>Checks a number of objects.</summary>
    internal void CheckObjects(int count) => Check(count <= limits.Objects);

    private static void Check(bool within)
    {
        if (!within)
        {
            throw new KdbxException(DatabaseError.TooLarge);
        }
    }
}
