namespace QKeyhold.Core.Tests;

/// <summary>The watchdog of every test project, in a test process of its own.</summary>
public sealed class HangWatchdogTests
{
    /// <summary>Runs only when named, by the test below.</summary>
    [Fact(Explicit = true)]
    public void Hangs()
    {
        using var never = new ManualResetEvent(false);
        never.WaitOne();
    }

    [Fact]
    public async Task A_test_that_hangs_is_named_and_ends_the_process()
    {
        var (code, text) = await ChildTest.RunAsync(
            typeof(HangWatchdogTests),
            nameof(Hangs),
            ("QKEYHOLD_TEST_WAIT_SECONDS", "1")
        );

        Assert.True(code != 0, text);
        Assert.Contains(
            $"HANG: still running after 4 s: {typeof(HangWatchdogTests).FullName}.{nameof(Hangs)}",
            text,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Only_a_test_past_the_limit_is_reported()
    {
        var clock = new ManualClock();
        var tests = new RunningTests(TimeSpan.FromSeconds(120), clock);
        tests.Start("1", "first");
        clock.Now += TimeSpan.FromSeconds(60);
        tests.Start("2", "second");
        clock.Now += TimeSpan.FromSeconds(59);
        Assert.Null(tests.Overdue());

        clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal("HANG: still running after 120 s: first", tests.Overdue());

        tests.End("1");
        Assert.Null(tests.Overdue());
    }
}
