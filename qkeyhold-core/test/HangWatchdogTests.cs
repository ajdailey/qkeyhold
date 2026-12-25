using System.Diagnostics;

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
        var runner = Environment.ProcessPath!;
        string[] program =
            Path.GetFileNameWithoutExtension(runner) == "dotnet"
                ? [typeof(HangWatchdogTests).Assembly.Location]
                : [];
        var name = $"{typeof(HangWatchdogTests).FullName}.{nameof(Hangs)}";
        var start = new ProcessStartInfo(
            runner,
            [.. program, "-method", name, "-explicit", "only", "-noColor"]
        )
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            Environment = { ["QKEYHOLD_TEST_WAIT_SECONDS"] = "1" },
        };
        using var process = Process.Start(start)!;
        try
        {
            var texts = await Task.WhenAll(
                    process.StandardOutput.ReadToEndAsync(CancellationToken.None),
                    process.StandardError.ReadToEndAsync(CancellationToken.None)
                )
                .Bounded();
            await process.WaitForExitAsync(CancellationToken.None).Bounded();

            var text = string.Concat(texts);
            Assert.True(process.ExitCode != 0, text);
            Assert.Contains(
                $"HANG: still running after 4 s: {name}",
                text,
                StringComparison.Ordinal
            );
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None).Bounded();
            }
        }
    }

    [Fact]
    public void Only_a_test_past_the_limit_is_reported()
    {
        var clock = new Clock();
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

    private sealed class Clock : TimeProvider
    {
        internal TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }
}
