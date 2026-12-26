using QKeyhold.Core.Databases;

namespace QKeyhold.Kdbx;

/// <summary>
/// The most the reader spends on one file. The module README gives the reasons for the values.
/// </summary>
internal sealed record KdbxLimits
{
    /// <summary>The bytes of all fields of the header.</summary>
    internal int HeaderBytes { get; init; } = 16 << 20;

    /// <summary>The fields of the header.</summary>
    internal int HeaderFields { get; init; } = 1024;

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

    /// <summary>
    /// The memory of the open database as <see cref="Memory.ModelSize"/> counts it: values, texts,
    /// objects and what the program does not know.
    /// </summary>
    internal long RetainedBytes { get; init; } = 1280L << 20;

    /// <summary>One block. Clients write 1 MiB, and the format allows 2 GiB.</summary>
    internal int BlockBytes { get; init; } = 256 << 20;

    /// <summary>The nesting of the document, unknown elements included.</summary>
    internal int Depth { get; init; } = 256;

    /// <summary>The elements of the document.</summary>
    internal int Elements { get; init; } = 32_000_000;

    /// <summary>Entries with their history, attachments, groups and unknown elements, each on its own.</summary>
    internal int Objects { get; init; } = 1_000_000;

    /// <summary>
    /// How long the reading of the file may go on after a cancel or a failure, to leave no content behind:
    /// <see cref="IO.GzipContentStream"/>. A file that takes longer is large, or made to take long.
    /// </summary>
    internal TimeSpan EndTime { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Measures <see cref="EndTime"/>.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;
}

/// <summary>Counts what one file has used of <see cref="KdbxLimits"/>.</summary>
/// <param name="limits">The limits.</param>
/// <param name="cancel">Asked with each step and each read of the file.</param>
internal sealed class Budget(KdbxLimits limits, CancellationToken cancel)
{
    private long _bytes = limits.ExpandedBytes;
    private int _elements = limits.Elements;

    /// <summary>More than the parser reads ahead.</summary>
    private const int ReadAhead = 1 << 17;

    /// <summary>What is left of a step, or null before the document.</summary>
    private int? _step;

    /// <summary>The most bytes of a text that becomes a string.</summary>
    internal int TextBytes => limits.StepBytes;

    /// <summary>The most objects of a kind.</summary>
    internal int MostObjects => limits.Objects;

    /// <summary>The most elements of the document.</summary>
    internal int MostElements => limits.Elements;

    private bool _isEnding;

    /// <summary>When a source first met the cancel, or the rest began to be read.</summary>
    private long? _endStarted;

    /// <summary>The expanded bytes that are left.</summary>
    internal long BytesLeft => _bytes;

    /// <summary>
    /// Ends the work when it was canceled. After <see cref="StartEnd"/> only the time ends it.
    /// </summary>
    internal void CheckCancel()
    {
        if (_isEnding)
        {
            CheckSource();
            return;
        }
        cancel.ThrowIfCancellationRequested();
    }

    /// <summary>
    /// For what lies below the expansion of the content. A cancel in the middle of a block would leave the
    /// rest unreadable, so here it only starts the time, and <see cref="CheckCancel"/> above ends the work.
    /// </summary>
    internal void CheckSource()
    {
        if (_endStarted is null)
        {
            if (!_isEnding && !cancel.IsCancellationRequested)
            {
                return;
            }
            _endStarted = limits.Clock.GetTimestamp();
        }
        if (limits.Clock.GetElapsedTime(_endStarted.Value) > limits.EndTime)
        {
            throw new OperationCanceledException(cancel);
        }
    }

    /// <summary>The work has failed or was canceled, and only the rest is read.</summary>
    internal void StartEnd() => _isEnding = true;

    /// <summary>Counts memory the open database will hold, before it is taken.</summary>
    internal void Retain(long bytes)
    {
        // An edit that is refused takes nothing, so a smaller one can follow.
        Check(bytes <= Retained);
        Retained -= bytes;
    }

    /// <summary>What is left of the memory; below 0 after <see cref="RetainAlways"/>.</summary>
    internal long Retained { get; set; } = limits.RetainedBytes;

    /// <summary>Counts memory without a limit, for the little a deletion takes or gives back.</summary>
    internal void RetainAlways(long bytes) => Retained -= bytes;

    /// <summary>Counts expanded bytes.</summary>
    internal void SpendBytes(int count)
    {
        CheckCancel();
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
        CheckCancel();
        StartStep();
        _elements--;
        Check(_elements >= 0 && depth < limits.Depth);
    }

    /// <summary>
    /// Checks the length of a tag that is written. The parser reads some more before it takes a tag.
    /// </summary>
    internal void CheckTag(long length) => Check(length <= limits.StepBytes - ReadAhead);

    /// <summary>Checks the header of a file, whose fields and items are as many as given.</summary>
    internal void CheckHeader(int bytes, int fields, int items) =>
        Check(
            bytes <= limits.HeaderBytes
                && fields <= limits.HeaderFields
                && items <= limits.DictionaryItems
        );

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
