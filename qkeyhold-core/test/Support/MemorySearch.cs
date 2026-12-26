using System.Globalization;
using System.Runtime.InteropServices;

namespace QKeyhold.Testing;

/// <summary>
/// Searches what a process can write to: its objects, native memory and stacks. Only Linux shows a program
/// the memory of itself and of the processes it started.
/// </summary>
internal sealed class MemorySearch
{
    /// <summary>
    /// Two parts overlap by this much on each side, more than any buffer of the program has in front of a
    /// key.
    /// </summary>
    internal const int Overlap = 1 << 16;

    private const int PartBytes = 1 << 20;

    private readonly byte[][] _needles;

    /// <summary>The numbers of the needles by their first two bytes, or null.</summary>
    private readonly int[]?[] _byStart = new int[]?[1 << 16];

    /// <param name="needles">What to look for: at least 16 bytes each.</param>
    internal MemorySearch(IReadOnlyList<byte[]> needles)
    {
        Assert.All(needles, needle => Assert.InRange(needle.Length, 16, Overlap));
        _needles = [.. needles];
        foreach (var same in Enumerable.Range(0, needles.Count).GroupBy(i => Start(_needles[i])))
        {
            _byStart[same.Key] = [.. same];
        }
    }

    /// <summary>
    /// A buffer for <see cref="Read"/>. One serves all searches of a process: enough large pinned arrays start
    /// a collection.
    /// </summary>
    internal static byte[] NewBuffer() => GC.AllocateArray<byte>(PartBytes, pinned: true);

    /// <summary>Counts each needle in the memory of another process.</summary>
    internal static Dictionary<string, int> Count(int process, Dictionary<string, byte[]> needles)
    {
        string[] names = [.. needles.Keys];
        var search = new MemorySearch([.. needles.Values]);
        var found = new Dictionary<string, int>();
        var parts = Parts(process.ToString(CultureInfo.InvariantCulture))
            .Where(each => each.IsUsed)
            .Select(each => (each.From, each.To));
        Read(
            process.ToString(CultureInfo.InvariantCulture),
            [.. parts],
            NewBuffer(),
            (_, bytes, first, end) =>
                search.Find(bytes, first, end, (needle, _) =>
                    found[names[needle]] = found.GetValueOrDefault(names[needle]) + 1
                )
        );
        return found;
    }

    /// <summary>Counts the needles in the native memory and the stacks of this process.</summary>
    internal static int CountNative(IReadOnlyList<byte[]> needles)
    {
        var search = new MemorySearch(needles);
        var buffer = NewBuffer();
        var parts = Parts("self");
        var (heap, last) = Heap(parts, Address(buffer));
        var found = 0;
        Read(
            "self",
            [
                .. parts
                    .Where((each, i) => each.IsUsed && (i < heap || i > last))
                    .Select(each => (each.From, each.To)),
            ],
            buffer,
            (_, bytes, first, end) => search.Find(bytes, first, end, (_, _) => found++)
        );
        return found;
    }

    /// <summary>
    /// Hands out the memory of this process where the garbage collector keeps arrays, which it reserves in one
    /// piece. What a library has elsewhere is no array, though it can look like one.
    /// </summary>
    /// <param name="buffer">From <see cref="NewBuffer"/>. Its own content is left out.</param>
    /// <param name="part">Receives each part.</param>
    internal static void ReadOwnArrays(byte[] buffer, MemoryPart part)
    {
        var own = Address(buffer);
        var parts = Parts("self");
        var (first, last) = Heap(parts, own);
        var used = new List<(long From, long To)>();
        foreach (var (from, to, isUsed, _) in parts[first..(last + 1)])
        {
            if (isUsed && from <= own && own < to)
            {
                used.Add((from, own));
                used.Add((own + buffer.Length, to));
            }
            else if (isUsed)
            {
                used.Add((from, to));
            }
        }
        Read("self", used, buffer, part);
    }

    /// <summary>Hands out each place in a range where a needle starts, with the number of the needle.</summary>
    internal void Find(ReadOnlySpan<byte> bytes, int first, int end, Action<int, int> hit)
    {
        for (var at = first; at < Math.Min(end, bytes.Length - 1); at++)
        {
            if (_byStart[Start(bytes[at..])] is not { } numbers)
            {
                continue;
            }
            foreach (var number in numbers)
            {
                if (bytes[at..].StartsWith(_needles[number]))
                {
                    hit(number, at);
                }
            }
        }
    }

    private static long Address(byte[] pinned) =>
        Marshal.UnsafeAddrOfPinnedArrayElement(pinned, 0).ToInt64();

    /// <summary>The first and the last part of the piece the garbage collector has reserved.</summary>
    /// <param name="parts">The memory of this process.</param>
    /// <param name="inside">An address in the piece.</param>
    private static (int First, int Last) Heap(
        List<(long From, long To, bool IsUsed, bool IsNamed)> parts,
        long inside
    )
    {
        var at = parts.FindIndex(each => each.From <= inside && inside < each.To);
        var (first, last) = (at, at);
        while (first > 0 && !parts[first - 1].IsNamed && parts[first - 1].To == parts[first].From)
        {
            first--;
        }
        while (
            last + 1 < parts.Count
            && !parts[last + 1].IsNamed
            && parts[last + 1].From == parts[last].To
        )
        {
            last++;
        }
        return (first, last);
    }

    private static int Start(ReadOnlySpan<byte> bytes) => bytes[0] | (bytes[1] << 8);

    private static void Read(
        string process,
        List<(long From, long To)> parts,
        byte[] buffer,
        MemoryPart part
    )
    {
        const int step = PartBytes - (2 * Overlap);
        using var memory = File.OpenHandle($"/proc/{process}/mem");
        foreach (var (from, to) in parts)
        {
            for (var at = from; at < to; at += step)
            {
                var start = Math.Max(from, at - Overlap);
                var bytes = buffer.AsSpan(0, (int)Math.Min(PartBytes, to - start));
                try
                {
                    bytes = bytes[..RandomAccess.Read(memory, bytes, start)];
                }
                catch (IOException)
                {
                    // A page that is not there, as behind the end of a stack.
                    continue;
                }
                // Most of what the garbage collector holds is unused.
                if (bytes.ContainsAnyExcept((byte)0))
                {
                    var first = (int)(at - start);
                    part(start, bytes, first, Math.Min(first + step, bytes.Length));
                }
            }
        }
    }

    private static List<(long From, long To, bool IsUsed, bool IsNamed)> Parts(string process) =>
        [
            .. File.ReadAllLines($"/proc/{process}/maps")
                .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                // Address, rights, offset, device and number; a file or a stack has a name behind them.
                .Select(fields =>
                    (
                        Number(fields[0].Split('-')[0]),
                        Number(fields[0].Split('-')[1]),
                        fields[1].StartsWith("rw", StringComparison.Ordinal),
                        fields.Length > 5
                    )
                ),
        ];

    private static long Number(string text) =>
        long.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}

/// <summary>Takes one part of the memory of a process, and can change the bytes.</summary>
/// <param name="address">Of the first byte.</param>
/// <param name="bytes">The part.</param>
/// <param name="first">The first place where what it finds counts, so that nothing counts twice.</param>
/// <param name="end">Behind the last such place.</param>
internal delegate void MemoryPart(long address, Span<byte> bytes, int first, int end);
