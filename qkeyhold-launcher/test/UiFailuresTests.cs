using Microsoft.Extensions.Logging.Abstractions;

namespace QKeyhold.Launcher.Tests;

public sealed class UiFailuresTests
{
    private readonly ManualClock _clock = new();
    private readonly UiFailures _failures;

    public UiFailuresTests() => _failures = new UiFailures(NullLogger.Instance, _clock);

    [Fact]
    public void A_burst_past_the_limit_ends_the_program()
    {
        for (var i = 0; i < UiFailures.Limit; i++)
        {
            Assert.True(Fail());
        }
        Assert.False(Fail());
    }

    [Fact]
    public void Failures_spread_over_time_do_not()
    {
        for (var i = 0; i < 3 * UiFailures.Limit; i++)
        {
            Assert.True(Fail());
            _clock.Now += UiFailures.Window / 5;
        }
    }

    private bool Fail() => _failures.Continue(new InvalidOperationException());

    private sealed class ManualClock : TimeProvider
    {
        internal TimeSpan Now { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }
}
