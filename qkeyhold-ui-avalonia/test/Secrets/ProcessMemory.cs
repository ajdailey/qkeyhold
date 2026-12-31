using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>Searches the memory of this process, managed and native. Linux only.</summary>
internal static class ProcessMemory
{
    private const int _part = 1 << 20;

    private const byte _mask = 0x5A;

    /// <summary>Counts the places that hold each of some patterns.</summary>
    /// <param name="masked">
    /// The patterns, each byte with 0x5A mixed in. The memory is compared in that form too: a pattern in clear text
    /// would be found on the stack and in saved registers of the search.
    /// </param>
    internal static int[] Count(params byte[][] masked)
    {
        var overlap = masked.Max(each => each.Length);
        var counts = new int[masked.Length];
        var buffer = GC.AllocateArray<byte>(_part + overlap, pinned: true);
        try
        {
            using var memory = File.OpenHandle("/proc/self/mem");
            foreach (var (start, end) in Regions())
            {
                for (var at = start; at < end; at += _part)
                {
                    var part = buffer.AsSpan(0, (int)Math.Min(buffer.Length, end - at));
                    part = part[..Read(memory, part, at)];
                    foreach (ref var each in part)
                    {
                        each ^= _mask;
                    }
                    for (var index = 0; index < masked.Length; index++)
                    {
                        counts[index] += CountIn(part, at, masked[index], buffer);
                    }
                }
            }
            return counts;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static int Read(SafeFileHandle memory, Span<byte> part, long at)
    {
        var read = 0;
        try
        {
            while (
                read < part.Length
                && RandomAccess.Read(memory, part[read..], at + read) is > 0 and var more
            )
            {
                read += more;
            }
        }
        catch (IOException)
        {
            // The kernel does not let every region be read, and one can be gone by now.
        }
        return read;
    }

    private static int CountIn(ReadOnlySpan<byte> part, long at, byte[] pattern, byte[] own)
    {
        var count = 0;
        var offset = 0;
        while (part[offset..].IndexOf(pattern) is >= 0 and var found)
        {
            offset += found;
            // A match that starts in the next part is counted there.
            if (offset < _part && !Holds(own, at + offset))
            {
                count++;
            }
            offset++;
        }
        return count;
    }

    private static bool Holds(byte[] array, long address)
    {
        var start = Marshal.UnsafeAddrOfPinnedArrayElement(array, 0).ToInt64();
        return address >= start && address < start + array.Length;
    }

    /// <summary>
    /// The list can change while it is read, as the heap grows, and then has a region twice or not at all. Two equal
    /// readings are taken for the truth.
    /// </summary>
    private static List<(long Start, long End)> Regions()
    {
        var lines = File.ReadAllLines("/proc/self/maps");
        for (var tries = 0; tries < 100; tries++)
        {
            var again = File.ReadAllLines("/proc/self/maps");
            if (lines.SequenceEqual(again))
            {
                return
                [
                    .. lines
                        .Select(line => line.Split(' ', 3))
                        .Where(parts => parts[1].StartsWith("rw", StringComparison.Ordinal))
                        .Select(parts => parts[0].Split('-'))
                        .Select(ends => (Address(ends[0]), Address(ends[1])))
                        .Where(region => region.Item1 >= 0 && region.Item2 > region.Item1),
                ];
            }
            lines = again;
        }
        throw new InvalidOperationException("The list of the memory does not come to rest.");
    }

    private static long Address(string text) =>
        (long)ulong.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
