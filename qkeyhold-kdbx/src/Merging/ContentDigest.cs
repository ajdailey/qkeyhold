using System.Runtime.InteropServices;
using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Makes one mark of the content of an entry or a group, so that many versions can be compared at once. Two
/// forms of the same content have the same mark: clients write an empty text or none, order the fields,
/// separate tags by comma or semicolon, and drop the standard icon beside a custom one.
/// </summary>
/// <param name="cancel">Asked with each digest, and within a large one.</param>
internal sealed class ContentDigest(CancellationToken cancel) : IDisposable
{
    private readonly ContentWriter _writer = Writer(isStable: false, cancel);

    /// <summary>One with a fixed key, for an order that is the same in every plan.</summary>
    private ContentWriter? _stable;

    /// <summary>Ends the work, for the loops of those who compare.</summary>
    internal CancellationToken Cancel => cancel;

    /// <summary>Icons that the result does not have. What refers to one has none.</summary>
    internal IReadOnlySet<Guid> DeadIcons
    {
        get => _writer.DeadIcons;
        set => _writer.DeadIcons = value;
    }

    /// <summary>The digests made so far: most of the work of a plan, for tests.</summary>
    internal long Count { get; private set; }

    /// <summary>Gets the number of each digest before it is made, for tests.</summary>
    internal Action<long>? Before { get; init; }

    /// <summary>A version with its content and time.</summary>
    /// <param name="entry">The version.</param>
    /// <param name="hasHistory">Whether the versions inside it count too.</param>
    internal VersionMark Version(KdbxEntry entry, bool hasHistory)
    {
        _writer.WriteKnown(entry, hasHistory);
        return new(Mark(), Unknown(entry), MergeTime.Seconds(entry.Times?.Modified));
    }

    /// <summary>A group without its content, its custom data and what this program does not know.</summary>
    internal ContentMark Group(KdbxGroup group)
    {
        _writer.WriteKnown(group);
        return Mark();
    }

    /// <summary>One unknown element.</summary>
    internal ContentMark Unknown(UnknownElement element)
    {
        _writer.Write(element);
        return Mark();
    }

    /// <summary>One value.</summary>
    internal ContentMark Value(SecretValue? value)
    {
        _writer.Write(value);
        return Mark();
    }

    /// <summary>An attachment, whose digest is made once.</summary>
    internal ContentMark Attachment(SecretValue value) => ToMark(_writer.Content(value));

    /// <summary>The parts in which two versions of an entry differ.</summary>
    internal MergeParts Differences(KdbxEntry one, KdbxEntry other)
    {
        var found = Differences(
            ContentWriter.EntryParts,
            part => _writer.Write(one, part),
            part => _writer.Write(other, part)
        );
        return Unknown(one) == Unknown(other) ? found : found | MergeParts.OtherData;
    }

    /// <summary>The parts in which two versions of a group differ, but for its custom data.</summary>
    internal MergeParts Differences(KdbxGroup one, KdbxGroup other) =>
        Differences(
            ContentWriter.GroupParts,
            part => _writer.Write(one, part),
            part => _writer.Write(other, part)
        );

    /// <summary>
    /// Puts versions in an order that depends on nothing but their contents. Each is read once, before the
    /// sort, which would hide a cancel.
    /// </summary>
    internal IEnumerable<MarkedVersion> Order(List<MarkedVersion> versions)
    {
        const int Size = HMACSHA256.HashSizeInBytes;
        using var digests = new SecretBytes(versions.Count * Size);
        for (var i = 0; i < versions.Count; i++)
        {
            Stable.WriteWhole(versions[i].Entry, hasHistory: true);
            Finish(digests.Span.Slice(i * Size, Size));
        }
        int[] order = [.. Enumerable.Range(0, versions.Count)];
        order.AsSpan().Sort((one, other) => Digest(one).SequenceCompareTo(Digest(other)));
        return order.Select(i => versions[i]).ToList();

        Span<byte> Digest(int i) => digests.Span.Slice(i * Size, Size);
    }

    /// <summary>Puts two present versions in an order that depends on nothing but them.</summary>
    internal int Compare(KdbxEntry one, KdbxEntry other) =>
        Compare(one, other, (writer, entry) => writer.WriteWhole(entry, hasHistory: false));

    /// <summary>The same for two groups.</summary>
    internal int Compare(KdbxGroup one, KdbxGroup other) =>
        Compare(one, other, (writer, group) => writer.WriteKnown(group));

    /// <summary>The same for two values.</summary>
    internal int Compare(SecretValue? one, SecretValue? other) =>
        Compare(one, other, (writer, value) => writer.Write(value));

    /// <summary>The same for two unknown elements.</summary>
    internal int Compare(UnknownElement one, UnknownElement other) =>
        Compare(one, other, (writer, element) => writer.Write(element));

    public void Dispose()
    {
        _writer.Dispose();
        _stable?.Dispose();
    }

    private static ContentWriter Writer(bool isStable, CancellationToken cancel)
    {
        using var key = new SecretBytes(HMACSHA256.HashSizeInBytes);
        if (!isStable)
        {
            RandomNumberGenerator.Fill(key.Span);
        }
        return new ContentWriter(key.Span, cancel);
    }

    private ContentWriter Stable
    {
        get
        {
            _stable ??= Writer(isStable: true, cancel);
            _stable.DeadIcons = DeadIcons;
            return _stable;
        }
    }

    private void Start()
    {
        Count++;
        Before?.Invoke(Count);
    }

    /// <summary>Ends a digest with the fixed key.</summary>
    private void Finish(Span<byte> digest)
    {
        Start();
        Stable.Finish(digest);
    }

    /// <summary>
    /// The digests in between stand for the contents, because the key is no secret here. They are cleared.
    /// </summary>
    private int Compare<T>(T one, T other, Action<ContentWriter, T> write)
    {
        Span<byte> digests = stackalloc byte[2 * HMACSHA256.HashSizeInBytes];
        try
        {
            var first = digests[..HMACSHA256.HashSizeInBytes];
            var second = digests[HMACSHA256.HashSizeInBytes..];
            write(Stable, one);
            Finish(first);
            write(Stable, other);
            Finish(second);
            return first.SequenceCompareTo(second);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(digests);
        }
    }

    private MergeParts Differences(
        MergeParts[] parts,
        Action<MergeParts> one,
        Action<MergeParts> other
    )
    {
        var found = MergeParts.None;
        foreach (var part in parts)
        {
            one(part);
            var mark = Mark();
            other(part);
            found |= mark == Mark() ? MergeParts.None : part;
        }
        return found;
    }

    /// <summary>What this program does not know of an entry; the default for nothing.</summary>
    private ContentMark Unknown(KdbxEntry entry)
    {
        var hasAny = false;
        foreach (var node in ContentWriter.EntryNodes(entry))
        {
            if (node.UnknownElements.Count > 0)
            {
                hasAny = true;
                _writer.Write(ContentWriter.Kind(node));
                _writer.WriteUnknown(node);
            }
        }
        return hasAny ? Mark() : default;
    }

    private ContentMark Mark()
    {
        Start();
        Span<byte> digest = stackalloc byte[HMACSHA256.HashSizeInBytes];
        _writer.Finish(digest);
        return ToMark(digest);
    }

    private static ContentMark ToMark(ReadOnlySpan<byte> digest)
    {
        var numbers = MemoryMarshal.Cast<byte, ulong>(digest);
        return new(numbers[0], numbers[1], numbers[2], numbers[3]);
    }
}
