using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>A read is whole or fails, whenever the database is disposed.</summary>
public sealed class SecretValueTests
{
    private const int Size = 100_000;

    /// <summary>The dispose runs from start to end inside the read.</summary>
    [Fact]
    public async Task A_dispose_on_another_thread_leaves_a_running_read_whole()
    {
        using var pool = Pool();
        var value = Take(pool, 1);
        var inside = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var disposed = new ManualResetEventSlim();
        var read = Task.Run(
            () =>
                value.Read(bytes =>
                {
                    inside.SetResult();
                    Assert.True(disposed.Wait(TestSettings.Bound));
                    return bytes.ToArray();
                }),
            TestContext.Current.CancellationToken
        );

        await inside.Task.Bounded();
        pool.Dispose();
        Assert.False(pool.IsCleared);
        Assert.Throws<ObjectDisposedException>(value.ToBytes);
        disposed.Set();

        Assert.Equal(MockFile.Repeat(1, Size), await read.Bounded());
        Assert.True(pool.IsCleared);
    }

    [Fact]
    public void A_read_can_read_and_dispose()
    {
        using var pool = Pool();
        var first = Take(pool, 1);
        var second = Take(pool, 2);

        var copy = first.Read(bytes =>
        {
            Assert.Equal(MockFile.Repeat(2, Size), second.Bytes());
            pool.Dispose();
            Assert.Throws<ObjectDisposedException>(second.Bytes);
            pool.Dispose();
            return bytes.ToArray();
        });

        Assert.Equal(MockFile.Repeat(1, Size), copy);
        Assert.True(pool.IsCleared);
    }

    /// <summary>A lock held during the read would never end here.</summary>
    [Fact]
    public void A_read_can_wait_for_a_read_and_a_dispose_on_another_thread()
    {
        using var pool = Pool();
        var value = Take(pool, 1);

        var copy = value.Read(bytes =>
        {
            Wait(() => Assert.Equal(Size, value.Bytes().Length));
            Wait(pool.Dispose);
            return bytes.ToArray();
        });

        Assert.Equal(MockFile.Repeat(1, Size), copy);

        static void Wait(Action action)
        {
            var thread = new Thread(() => action()) { IsBackground = true };
            thread.Start();
            Assert.True(thread.Join(TestSettings.Bound));
        }
    }

    [Fact]
    public void A_read_that_fails_lets_the_dispose_clear()
    {
        using var pool = Pool();
        var value = Take(pool, 1);

        Assert.Throws<InvalidOperationException>(() =>
            value.Read<int>(_ =>
            {
                pool.Dispose();
                throw new InvalidOperationException();
            })
        );

        Assert.True(pool.IsCleared);
    }

    /// <summary>Nothing but the running read refers to the database.</summary>
    [Fact]
    public void The_garbage_collector_clears_nothing_during_a_read() =>
        Assert.Equal(MockFile.Repeat(1, Size), ReadUnreferenced());

    /// <summary>
    /// An object that is finalized after the database can still hold a value. It must not read zeros.
    /// </summary>
    [Fact]
    public void A_read_after_the_garbage_collector_cleared_the_database_fails()
    {
        // A collection another test caused in between can finalize the holder alone. It then keeps the
        // database, whose value has to be whole; the next round tries again.
        for (var round = 0; round < 100; round++)
        {
            var kept = new StrongBox<SecretValue?>();
            Abandon(kept);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.NotNull(kept.Value);
            try
            {
                Assert.Equal(MockFile.Repeat(1, Size), kept.Value.Bytes());
            }
            catch (ObjectDisposedException)
            {
                // What this test waits for.
                return;
            }
        }
        Assert.Fail("The database was never finalized.");
    }

    /// <summary>As a save would read it: every value, or an error.</summary>
    [Fact]
    public void A_database_disposed_between_two_reads_ends_the_reading()
    {
        var fields = string.Concat(
            Enumerable
                .Range(0, 10)
                .Select(i => $"<String><Key>{i}</Key><Value>mock {i}</Value></String>")
        );
        using var database = MockDocument.Open(
            MockFile.Version4(MockFile.Wrap(MockFile.Entry(fields)))
        );
        var read = new List<string>();

        Assert.Throws<ObjectDisposedException>(() =>
        {
            foreach (var field in database.Root.Group.Entries[0].Fields)
            {
                read.Add(field.Value!.Read(Encoding.UTF8.GetString));
                if (read.Count == 5)
                {
                    database.Dispose();
                }
            }
        });

        Assert.Equal(Enumerable.Range(0, 5).Select(i => $"mock {i}"), read);
    }

    [Fact]
    public void A_copy_belongs_to_the_caller()
    {
        using var pool = Pool();
        using var copy = Take(pool, 1).ToBytes();

        pool.Dispose();

        Assert.Equal(MockFile.Repeat(1, Size), copy.Span.ToArray());
    }

    /// <summary>A span or a memory of the pool would outlive the hold on it.</summary>
    [Fact]
    public void No_public_member_hands_out_the_memory_of_the_pool() =>
        Assert.DoesNotContain(
            typeof(SecretValue).GetMembers(BindingFlags.Public | BindingFlags.Instance),
            member =>
                member is MethodInfo { ReturnType: var type }
                && (type.IsByRefLike || type.Name.Contains("Memory", StringComparison.Ordinal))
        );

    /// <summary>Optimized, because other code keeps a local variable to the end of the method.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static byte[] ReadUnreferenced() =>
        Unreferenced()
            .Read(bytes =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                return bytes.ToArray();
            });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static SecretValue Unreferenced()
    {
#pragma warning disable CA2000 // The case is a pool nobody disposes.
        return Take(Pool(), 1);
#pragma warning restore CA2000
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Abandon(StrongBox<SecretValue?> kept) =>
        _ = new Keeper(Unreferenced(), kept);

    private static SecretPool Pool() => new(new Budget(new KdbxLimits(), default));

    private static SecretValue Take(SecretPool pool, byte content)
    {
        using var buffer = new SecretBuffer();
        buffer.GetSpan(Size)[..Size].Fill(content);
        buffer.Advance(Size);
        return pool.Take(buffer, false);
    }

    /// <summary>Hands out its value when it is finalized itself.</summary>
    private sealed class Keeper(SecretValue value, StrongBox<SecretValue?> kept)
    {
        ~Keeper() => kept.Value = value;
    }
}
