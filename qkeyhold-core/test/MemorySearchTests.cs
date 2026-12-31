using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace QKeyhold.Core.Tests;

/// <summary>What the search of the own memory finds. In a process of its own, where nothing else runs.</summary>
public sealed class MemorySearchTests
{
    private const int Bytes = 32;

    [Theory]
    [InlineData(nameof(Finds_a_block_of_a_library))]
    [InlineData(nameof(Leaves_out_stacks))]
    public async Task Tells_places_apart(string method)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux shows a program its own memory.");

        var (code, text) = await ChildTest.RunAsync(typeof(MemorySearchTests), method);

        Assert.True(code == 0, text);
        Assert.Contains("Total: 1", text, StringComparison.Ordinal);
    }

    [Fact(Explicit = true)]
    public void Finds_a_block_of_a_library()
    {
        var inverted = RandomNumberGenerator.GetBytes(Bytes);
        var block = Marshal.AllocHGlobal(Bytes);
        Marshal.Copy(Plain(inverted), 0, block, Bytes);

        var found = MemorySearch.FindNative([inverted]);

        Marshal.FreeHGlobal(block);
        Assert.StartsWith(
            $"needle 0 at {block:x} in ",
            Assert.Single(found),
            StringComparison.Ordinal
        );
    }

    /// <summary>Its own stack and that of a thread that waits.</summary>
    [Fact(Explicit = true)]
    public void Leaves_out_stacks()
    {
        var inverted = RandomNumberGenerator.GetBytes(Bytes);
        using var filled = new ManualResetEventSlim();
        using var searched = new ManualResetEventSlim();
        var other = new Thread(() =>
        {
            FillStack(Plain(inverted));
            filled.Set();
            searched.Wait(TestSettings.ProcessBound);
        });
        other.IsBackground = true;
        other.Start();
        Assert.True(filled.Wait(TestSettings.ProcessBound, TestContext.Current.CancellationToken));
        FillStack(Plain(inverted));

        var found = MemorySearch.FindNative([inverted]);

        searched.Set();
        other.Join();
        Assert.Empty(found);
    }

    /// <summary>Leaves so many copies that later calls on the same stack would not write over all.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FillStack(byte[] plain)
    {
        Span<byte> room = stackalloc byte[1 << 16];
        for (var at = 0; at < room.Length; at += Bytes)
        {
            plain.CopyTo(room[at..]);
        }
        Assert.Equal(plain[^1], room[^1]);
    }

    private static byte[] Plain(byte[] inverted)
    {
        byte[] plain = [.. inverted];
        MemorySearch.Invert(plain);
        return plain;
    }
}
