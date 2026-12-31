using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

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

    /// <summary>Looks for secrets in the native memory of this process, its stacks left out.</summary>
    /// <remarks>
    /// When the runtime pauses a thread, the registers of that thread are saved on its stack, and a garbage
    /// collection copies them to the stack of the thread that started it. Nothing clears them there. The secrets
    /// come inverted, because a plain one of this search would stay on the stack or in a register too.
    /// </remarks>
    /// <param name="inverted">What to look for, as <see cref="Invert"/> makes it.</param>
    /// <returns>For each find the number of the secret and the place, the first ones with the bytes around it.</returns>
    internal static List<string> FindNative(IReadOnlyList<byte[]> inverted)
    {
        var search = new MemorySearch(inverted);
        var buffer = NewBuffer();
        var parts = OwnParts();
        var (heap, last) = Heap(parts, Address(buffer));
        var stacks = StackPointers();
        List<string> found = [];
        Read(
            "self",
            [
                .. parts
                    .Where((each, i) => each.IsUsed && (i < heap || i > last))
                    .Select(each => (each.From, each.To))
                    .Where(each => !stacks.Any(at => each.From <= at && at < each.To)),
            ],
            buffer,
            (address, bytes, first, end) =>
            {
                Invert(bytes);
                List<(int Needle, int At)> hits = [];
                search.Find(bytes, first, end, (needle, at) => hits.Add((needle, at)));
                foreach (var (needle, at) in hits)
                {
                    found.Add(Place(needle, address, bytes, at, found.Count));
                }
            }
        );
        return found;
    }

    /// <summary>Turns every bit around.</summary>
    internal static void Invert(Span<byte> bytes)
    {
        foreach (ref var each in bytes)
        {
            each = (byte)~each;
        }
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
        var parts = OwnParts();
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

    /// <summary>
    /// Says where a find is, so that one failure in many runs is enough to tell its cause. The secrets of a
    /// test are mock ones.
    /// </summary>
    /// <param name="needle">The number of the needle.</param>
    /// <param name="address">Of the first byte of the part.</param>
    /// <param name="inverted">The part.</param>
    /// <param name="at">Where the needle starts in it.</param>
    /// <param name="before">The number of earlier finds.</param>
    private static string Place(
        int needle,
        long address,
        ReadOnlySpan<byte> inverted,
        int at,
        int before
    )
    {
        const int described = 4;
        const int around = 512;
        var place = address + at;
        var text = $"needle {needle} at {place:x}";
        if (before >= described)
        {
            return text;
        }
        var map = File.ReadLines("/proc/self/maps")
            .FirstOrDefault(line =>
            {
                var range = Range(line.Split(' ')[0]);
                return range.From <= place && place < range.To;
            });
        var first = Math.Max(at - around, 0);
        var hex = new StringBuilder();
        foreach (var each in inverted[first..Math.Min(at + around, inverted.Length)])
        {
            hex.Append(CultureInfo.InvariantCulture, $"{(byte)~each:X2}");
        }
        return $"{text} in [{map}], from {address + first:x}: {hex}";
    }

    /// <summary>An address in the stack of each thread.</summary>
    private static List<long> StackPointers()
    {
        List<long> found = [];
        foreach (var task in Directory.GetDirectories("/proc/self/task"))
        {
            // The kernel gives no pointer while another thread runs or waits for a processor.
            long? pointer = null;
            Assert.True(
                SpinWait.SpinUntil(
                    () => (pointer = StackPointer(Path.Combine(task, "syscall"))) is not null,
                    TestSettings.Bound
                ),
                "A thread never paused."
            );
            found.Add(pointer!.Value);
        }
        return found;
    }

    /// <returns>Null for a thread that runs, and 0 for one that has ended.</returns>
    private static long? StackPointer(string file)
    {
        try
        {
            // The last two fields are the pointer and the address of the code.
            return File.ReadAllText(file).Split(' ') is { Length: > 2 } fields
                ? Number(fields[^2][2..])
                : null;
        }
        catch (IOException)
        {
            // The thread has ended.
            return 0;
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

    /// <summary>
    /// The memory of this process. The kernel hands out the list in pieces, and when the garbage collector takes
    /// memory between two of them, they do not fit together. <see cref="Heap"/> would end there, and arrays count
    /// as native memory. So this reads until two lists are the same.
    /// </summary>
    private static List<(long From, long To, bool IsUsed, bool IsNamed)> OwnParts()
    {
        const int most = 1000;
        var last = Parts("self");
        for (var i = 0; i < most; i++)
        {
            var next = Parts("self");
            if (next.SequenceEqual(last))
            {
                return next;
            }
            last = next;
        }
        throw new InvalidOperationException("The memory of the process does not come to rest.");
    }

    private static List<(long From, long To, bool IsUsed, bool IsNamed)> Parts(string process) =>
        [
            .. File.ReadAllLines($"/proc/{process}/maps")
                .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                // Address, rights, offset, device and number; a file or a stack has a name behind them.
                .Select(fields =>
                    (
                        Range(fields[0]).From,
                        Range(fields[0]).To,
                        fields[1].StartsWith("rw", StringComparison.Ordinal),
                        fields.Length > 5
                    )
                ),
        ];

    private static (long From, long To) Range(string text) =>
        (Number(text.Split('-')[0]), Number(text.Split('-')[1]));

    private static long Number(string text) =>
        long.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}

/// <summary>Takes one part of the memory of a process, and can change the bytes.</summary>
/// <param name="address">Of the first byte.</param>
/// <param name="bytes">The part.</param>
/// <param name="first">The first place where what it finds counts, so that nothing counts twice.</param>
/// <param name="end">Behind the last such place.</param>
internal delegate void MemoryPart(long address, Span<byte> bytes, int first, int end);
