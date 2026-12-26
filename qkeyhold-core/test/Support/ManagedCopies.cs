using System.Runtime;
using System.Runtime.InteropServices;

namespace QKeyhold.Testing;

/// <summary>
/// Counts the arrays and strings of this process that have a secret in them, those that nothing refers
/// to included. While it exists the garbage collector does not run, so an array that was let go of stays
/// as it was. The process has to be one of its own: other tests would allocate too much.
/// </summary>
internal sealed class ManagedCopies : IDisposable
{
    private const ulong Mask = 0x5A5A5A5A5A5A5A5A;

    /// <summary>What the test may allocate until the end.</summary>
    private const long MostAllocated = 64L << 20;

    /// <summary>The types that can hold a secret, with the size of an element.</summary>
    private static readonly (ulong Type, int Size)[] _arrays =
    [
        (TypeOf<byte[]>(), 1),
        (TypeOf<char[]>(), 2),
        (TypeOf<int[]>(), 4),
        (TypeOf<uint[]>(), 4),
        (TypeOf<ulong[]>(), 8),
        (TypeOf<string>(), 2),
    ];

    private static readonly byte[] _buffer = MemorySearch.NewBuffer();

    private readonly byte[][] _masked;
    private readonly MemorySearch _search;
    private HashSet<long>[] _known;

    /// <summary>Starts to count.</summary>
    /// <param name="secrets">
    /// What to look for, which the test has to use. The caller's own arrays do not count, because they
    /// are there already.
    /// </param>
    internal ManagedCopies(params byte[][] secrets)
    {
        // Under the mask they are no copies themselves.
        _masked =
        [
            .. secrets.Select(each => each.Select(b => (byte)(b ^ (Mask & 0xFF))).ToArray()),
        ];
        _search = new MemorySearch(_masked);
        GC.Collect();
        Assert.True(GC.TryStartNoGCRegion(MostAllocated));
        _known = Find();
    }

    /// <summary>How many have each secret that did not have it at the last call.</summary>
    internal int[] CountNew()
    {
        var found = Find();
        int[] counts = [.. found.Zip(_known, (now, before) => now.Except(before).Count())];
        _known = found;
        return counts;
    }

    public void Dispose()
    {
        if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion)
        {
            GC.EndNoGCRegion();
        }
    }

    private HashSet<long>[] Find()
    {
        HashSet<long>[] found = [.. _masked.Select(_ => new HashSet<long>())];
        MemorySearch.ReadOwnArrays(_buffer, (address, bytes, first, end) =>
        {
            foreach (ref var word in MemoryMarshal.Cast<byte, ulong>(bytes))
            {
                word ^= Mask;
            }
            _search.Find(bytes, first, end, (needle, hit) =>
            {
                if (IsInArray(_buffer, hit, _masked[needle].Length))
                {
                    found[needle].Add(address + hit);
                }
            });
        });
        // A collection in between would have ended it.
        Assert.Equal(GCLatencyMode.NoGCRegion, GCSettings.LatencyMode);
        return found;
    }

    /// <summary>
    /// Tells an array from what is left on a stack or in the state of a library. In front of the elements
    /// stand the type and the length, and the secret can start behind other elements.
    /// </summary>
    private static bool IsInArray(ReadOnlySpan<byte> part, int hit, int length)
    {
        const int header = 2 * sizeof(ulong);
        var least = Math.Max(hit - MemorySearch.Overlap, 0);
        for (var start = hit & ~7; start >= least; start -= sizeof(ulong))
        {
            if (start + header > part.Length)
            {
                continue;
            }
            var words = MemoryMarshal.Cast<byte, ulong>(part.Slice(start, header));
            var type = words[0] ^ Mask;
            foreach (var (each, size) in _arrays)
            {
                if (each == type)
                {
                    // A string has 4 bytes of length and then its characters.
                    var isText = each == TypeOf<string>();
                    var count = isText ? (uint)(words[1] ^ Mask) : (long)(words[1] ^ Mask);
                    var content = start + (isText ? header - sizeof(uint) : header);
                    // A longer one would be no array of a test.
                    return count is >= 0 and <= int.MaxValue
                        && hit >= content
                        && content + (count * size) >= hit + length;
                }
            }
        }
        return false;
    }

    private static ulong TypeOf<T>() => (ulong)typeof(T).TypeHandle.Value;
}
