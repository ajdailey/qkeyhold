namespace QKeyhold.Testing;

/// <summary>A clock that stands still unless the test moves it.</summary>
internal sealed class ManualClock : TimeProvider
{
    internal TimeSpan Now { get; set; }

    /// <summary>What passes with each question.</summary>
    internal TimeSpan Step { get; set; }

    /// <summary>Whether each timer rings at once.</summary>
    internal bool Rings { get; set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    ) => new Timer(base.CreateTimer(callback, state, Due(dueTime), period), this);

    public override long GetTimestamp() => (Now += Step).Ticks;

    private TimeSpan Due(TimeSpan time) => Rings && time > TimeSpan.Zero ? TimeSpan.Zero : time;

    private sealed class Timer(ITimer real, ManualClock clock) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) =>
            real.Change(clock.Due(dueTime), period);

        public void Dispose() => real.Dispose();

        public ValueTask DisposeAsync() => real.DisposeAsync();
    }
}
