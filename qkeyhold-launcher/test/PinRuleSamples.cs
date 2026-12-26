using System.Buffers;
using System.Runtime.InteropServices;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// Code that breaks the rule of <see cref="PinRules"/> and never runs. A name with <c>Pins</c> breaks it,
/// one with <c>Allowed</c> does not.
/// </summary>
internal static class PinRuleSamples
{
#pragma warning disable CS0649, CA1823 // Never used, as the type says.
    private static readonly MemoryHandle PinsInAField;
#pragma warning restore CS0649, CA1823

    internal static void PinsMemory(Memory<char> text)
    {
        using var handle = text.Pin();
    }

    internal static object PinsReadOnlyMemory(ReadOnlyMemory<byte> bytes) => bytes.Pin();

    internal static async Task PinsMemoryInAsync(Memory<char> text)
    {
        using var handle = text.Pin();
        await Task.Yield();
    }

    internal static Func<Memory<byte>, IDisposable> PinsMemoryInLambda() => bytes => bytes.Pin();

    internal static void PinsThroughAnInterface(IPinnable text) => text.Unpin();

    internal static void PinsThroughAManager(MemoryManager<char> text) => text.Pin();

    internal static void PinsByParameter(ref MemoryHandle handle) => _ = PinsInAField;

    internal static object PinsWithHandle(char[] text) => GCHandle.Alloc(text, GCHandleType.Pinned);

    internal static async Task PinsWithHandleInAsync(char[] text)
    {
        await Task.Yield();
        GCHandle.Alloc(text, GCHandleType.Pinned).Free();
    }

    internal static void PinsWithTypedHandle(char[] text)
    {
        using var handle = new PinnedGCHandle<char[]>(text);
    }

    internal static unsafe char PinsFixed(char[] text)
    {
        fixed (char* first = text)
        {
            return *first;
        }
    }

    internal static unsafe char PinsFixedSpan(ReadOnlySpan<char> text)
    {
        fixed (char* first = text)
        {
            return *first;
        }
    }

    internal static async Task<char> PinsFixedInAsync(char[] text)
    {
        await Task.Yield();
        unsafe
        {
            fixed (char* first = text)
            {
                return *first;
            }
        }
    }

    internal static char[] AllowedPinnedArray() => GC.AllocateArray<char>(16, pinned: true);

    internal static Span<char> AllowedSpan(Memory<char> text) => text.Span;
}
