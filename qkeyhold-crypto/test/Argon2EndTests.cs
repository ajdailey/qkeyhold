using System.Collections.Concurrent;
using QKeyhold.Core.Cryptography;

namespace QKeyhold.Crypto.Tests;

/// <summary>What a derivation leaves behind, and how it ends.</summary>
public sealed class Argon2EndTests
{
    private static readonly byte[] _input = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];

    /// <summary>Slices of 100 blocks or more, so that helpers take part.</summary>
    private static Argon2Cost Cost(uint lanes, uint passes = 2) =>
        new(Argon2Variant.Id, passes, 400 * lanes, lanes);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void Every_buffer_is_cleared_after_a_normal_end(uint lanes)
    {
        using var watched = new WatchedMemory();
        var heldData = false;
        var argon2 = new Argon2
        {
            SliceStarts = (step, _) =>
            {
                if (step == 4)
                {
                    heldData = watched.HoldsData;
                }
            },
        };
        using var tag = argon2.Derive(_input, _input, Cost(lanes), 80, Cancel);

        Assert.True(heldData);
        // The blocks, the workers' memory, the hash and H0.
        Assert.Equal(4, watched.Count);
        watched.AssertCleared(4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Every_buffer_is_cleared_when_one_cannot_be_made(int failsAt)
    {
        using var watched = new WatchedMemory(failsAt);

        Assert.Throws<PlannedException>(() =>
            new Argon2().Derive(_input, _input, Cost(2), 32, Cancel)
        );

        // The one that failed has no owner yet and never held key data.
        watched.AssertClearedBut(failsAt);
    }

    /// <summary>The cancel comes at the start of a slice, in the first pass and in a later one.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(1, 6)]
    [InlineData(4, 0)]
    [InlineData(4, 6)]
    public void A_cancel_ends_the_work_and_clears_every_buffer(uint lanes, long at)
    {
        using var watched = new WatchedMemory();
        using var cancel = new CancellationTokenSource();
        var steps = new ConcurrentBag<long>();
        var argon2 = new Argon2
        {
            SliceStarts = (step, _) =>
            {
                steps.Add(step);
                if (step == at)
                {
                    cancel.Cancel();
                }
            },
        };

        Assert.Throws<OperationCanceledException>(() =>
            argon2.Derive(_input, _input, Cost(lanes), 32, cancel.Token)
        );

        Assert.Equal(at, steps.Max());
        watched.AssertCleared(4);
    }

    /// <summary>
    /// The passes asked for take days, so the test ends in time only if the cancel takes effect.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task A_cancel_from_another_thread_ends_the_work(uint lanes)
    {
        using var cancel = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var argon2 = new Argon2 { SliceStarts = (_, _) => started.TrySetResult() };
        var derive = Task.Run(
            () => argon2.Derive(_input, _input, Cost(lanes, uint.MaxValue), 32, cancel.Token),
            Cancel
        );
        await started.Task.Bounded();
        await cancel.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => derive.Bounded());
    }

    [Fact]
    public void A_canceled_token_starts_nothing()
    {
        using var watched = new WatchedMemory();

        Assert.Throws<OperationCanceledException>(() =>
            new Argon2().Derive(_input, _input, Cost(1), 32, new CancellationToken(true))
        );

        Assert.Equal(0, watched.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failure_reaches_the_caller_and_clears_every_buffer(bool isHelper)
    {
        Assert.SkipWhen(
            isHelper && Environment.ProcessorCount == 1,
            "One processor has no helper."
        );
        using var watched = new WatchedMemory();
        using var helping = new ManualResetEventSlim();
        var caller = Environment.CurrentManagedThreadId;
        var argon2 = new Argon2
        {
            SliceStarts = (_, _) =>
            {
                var isOnHelper = Environment.CurrentManagedThreadId != caller;
                if (isOnHelper)
                {
                    helping.Set();
                }
                else if (isHelper)
                {
                    // So that a helper gets a lane.
                    Assert.True(helping.Wait(TestSettings.Bound));
                }
                if (isOnHelper == isHelper)
                {
                    throw new PlannedException();
                }
            },
        };

        Assert.Throws<PlannedException>(() => argon2.Derive(_input, _input, Cost(4), 32, Cancel));

        watched.AssertCleared(4);
    }

    /// <summary>A full thread pool starts no helper, or starts it after the end.</summary>
    [Fact]
    public void A_pool_that_starts_nothing_changes_only_the_speed()
    {
        using var watched = new WatchedMemory();
        var asked = new List<IThreadPoolWorkItem>();
        var slices = 0;
        var argon2 = new Argon2
        {
            Start = asked.Add,
            SliceStarts = (_, _) => Interlocked.Increment(ref slices),
        };
        using var expected = new Argon2().Derive(_input, _input, Cost(8), 32, Cancel);
        using var actual = argon2.Derive(_input, _input, Cost(8), 32, Cancel);

        Assert.True(expected.Span.SequenceEqual(actual.Span));
        // Each helper is asked once, not once for each slice.
        Assert.Equal(Math.Min(8, Environment.ProcessorCount) - 1, asked.Count);
        Assert.Equal(8 * 8, slices);

        asked.ForEach(helper => helper.Execute());
        Assert.Equal(8 * 8, slices);
        watched.AssertCleared(8);
    }
}
