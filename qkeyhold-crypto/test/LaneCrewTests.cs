using System.Collections.Concurrent;

namespace QKeyhold.Crypto.Tests;

/// <summary>The crew without cryptography.</summary>
public sealed class LaneCrewTests
{
    [Fact]
    public void Every_lane_of_every_step_is_worked_on_once_and_in_order()
    {
        const int Lanes = 7;
        const int Steps = 2000;
        var done = new int[Lanes];
        var wrong = 0;
        var crew = new LaneCrew(Lanes, 3, (step, lane, _) =>
        {
            if (Interlocked.Increment(ref done[lane]) != step + 1)
            {
                Interlocked.Increment(ref wrong);
            }
        });
        for (var step = 0; step < Steps; step++)
        {
            crew.Run(step, alone: false);
            Assert.All(done, count => Assert.Equal(step + 1, count));
        }
        crew.Close();

        Assert.Equal(0, wrong);
    }

    [Fact]
    public void No_two_threads_have_one_number()
    {
        var busy = new int[4];
        var wrong = 0;
        var crew = new LaneCrew(16, 3, (_, _, worker) =>
        {
            if (Interlocked.Increment(ref busy[worker]) != 1)
            {
                Interlocked.Increment(ref wrong);
            }
            Thread.Yield();
            Interlocked.Decrement(ref busy[worker]);
        });
        for (var step = 0; step < 500; step++)
        {
            crew.Run(step, alone: false);
        }
        crew.Close();

        Assert.Equal(0, wrong);
    }

    /// <summary>A helper in the middle of a lane while the caller fails.</summary>
    [Fact]
    public void Closing_waits_for_a_helper_at_work()
    {
        using var helping = new ManualResetEventSlim();
        using var closing = new ManualResetEventSlim();
        var ended = false;
        var crew = new LaneCrew(2, 1, (_, _, worker) =>
        {
            if (worker == 0)
            {
                Assert.True(helping.Wait(TestSettings.Bound));
                throw new PlannedException();
            }
            helping.Set();
            Assert.True(closing.Wait(TestSettings.Bound));
            // Long enough for a caller that does not wait to be past its check.
            Thread.SpinWait(5_000_000);
            Volatile.Write(ref ended, true);
        });

        Assert.Throws<PlannedException>(() => crew.Run(0, alone: false));
        closing.Set();
        crew.Close();

        Assert.True(Volatile.Read(ref ended));
    }

    /// <summary>The caller fails with lanes left. A helper that took one would write to memory that was cleared.</summary>
    [Fact]
    public void A_helper_that_starts_after_the_end_finds_no_work()
    {
        var asked = new List<IThreadPoolWorkItem>();
        var count = 0;
        var crew = new LaneCrew(
            4,
            1,
            (_, _, _) =>
            {
                count++;
                throw new PlannedException();
            },
            asked.Add
        );

        Assert.Throws<PlannedException>(() => crew.Run(0, alone: false));
        crew.Close();
        Assert.Single(asked).Execute();

        Assert.Equal(1, count);
    }

    [Fact]
    public void Short_lanes_ask_nobody()
    {
        var asked = new ConcurrentBag<IThreadPoolWorkItem>();
        var count = 0;
        var crew = new LaneCrew(4, 3, (_, _, _) => count++, asked.Add);
        crew.Run(0, alone: true);
        crew.Close();

        Assert.Equal(4, count);
        Assert.Empty(asked);
    }
}
