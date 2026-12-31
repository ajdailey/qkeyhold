namespace QKeyhold.Launcher.Tests;

/// <summary>
/// Code that breaks the rule of <see cref="KeyCopyRules"/> and never runs. <c>Copies</c> starts the name
/// of what breaks it, <c>Allowed</c> that of what does not.
/// </summary>
internal static class KeyCopyRuleSamples
{
#pragma warning disable CS0649 // The field alone breaks the rule.
    internal static byte[]? CopiesInField;
#pragma warning restore CS0649

    internal static ulong[]? CopiesInProperty { get; set; }

    internal static byte[] CopiesByToArray(ReadOnlySpan<byte> key) => key.ToArray();

    internal static async Task<int> CopiesByToArrayInAsync(ReadOnlyMemory<byte> key)
    {
        await Task.Yield();
        return key.ToArray().Length;
    }

    internal static object CopiesByClone(Array key) => key.Clone();

    internal static int CopiesToNew(ReadOnlySpan<byte> key)
    {
        var copy = new byte[key.Length];
        key.CopyTo(copy);
        return copy.Length;
    }

    internal static async Task<int> CopiesToNewInAsync(Memory<uint> key)
    {
        await Task.Yield();
        var copy = new uint[8];
        key.CopyTo(copy);
        return copy.Length;
    }

    internal static async Task<int> CopiesKeptInAsync(ulong[] key)
    {
        await Task.Yield();
        return key.Length;
    }

    internal static Func<int> CopiesToNewInLambda(Memory<ulong> key) =>
        () => new ulong[key.Length].Length;

    internal static int CopiesToPinned(int length) =>
        GC.AllocateArray<byte>(length, pinned: true).Length;

    internal static async Task<int> CopiesToPinnedInAsync(int length)
    {
        await Task.Yield();
        return GC.AllocateUninitializedArray<byte>(length, pinned: true).Length;
    }

    internal static int CopiesByCollection(IEnumerable<byte> key)
    {
        byte[] copy = [.. key];
        return copy.Length;
    }

    internal static int CopiesToList(byte first)
    {
        var copy = new List<byte>(32) { first };
        return copy.Count;
    }

    internal static long CopiesToStream(ReadOnlySpan<byte> key)
    {
        using var copy = new MemoryStream();
        copy.Write(key);
        return copy.Length;
    }

    internal static void AllowedCopy(ReadOnlySpan<byte> key, Span<byte> target) =>
        key.CopyTo(target);

    internal static int AllowedConstants(int index)
    {
        ReadOnlySpan<byte> table = [1, 2, 3, 4];
        return table[index];
    }
}
