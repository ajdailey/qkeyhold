namespace QKeyhold.Testing;

/// <summary>A clock whose timers ring only when the test moves the time to them.</summary>
internal sealed class TimerClock : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<Timer> _timers = [];
    private TimeSpan _now;
    private int _rung;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>How many timers wait; a test awaits the one it is about to ring.</summary>
    internal int Waiting
    {
        get
        {
            lock (_gate)
            {
                return _timers.Count;
            }
        }
    }

    /// <summary>
    /// What the timers that wait were set to, in full seconds and in order. A stopped timer goes, and a new one
    /// comes, on a worker: where both happen, their number alone can be right too early.
    /// </summary>
    internal int[] Seconds
    {
        get
        {
            lock (_gate)
            {
                return
                [
                    .. _timers.Select(timer => (int)Math.Ceiling(timer.Wait.TotalSeconds)).Order(),
                ];
            }
        }
    }

    /// <summary>How many timers have rung, for a test that waits until some have.</summary>
    internal int Rung
    {
        get
        {
            lock (_gate)
            {
                return _rung;
            }
        }
    }

    /// <summary>How long the next timer still waits. There must be one.</summary>
    internal TimeSpan UntilNext
    {
        get
        {
            lock (_gate)
            {
                return _timers.Min(timer => timer.Due) - _now;
            }
        }
    }

    public override long GetTimestamp()
    {
        lock (_gate)
        {
            return _now.Ticks;
        }
    }

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + _now;

    /// <summary>Moves the time and rings every timer that is due.</summary>
    internal void Advance(TimeSpan time)
    {
        Timer[] due;
        lock (_gate)
        {
            _now += time;
            due = [.. _timers.Where(timer => timer.Due <= _now)];
            _timers.RemoveAll(due.Contains);
            _rung += due.Length;
        }
        foreach (var timer in due)
        {
            timer.Ring();
        }
    }

    /// <summary>Rings the timers that wait this long or less, and leaves the time as it is.</summary>
    internal void RingUpTo(TimeSpan wait)
    {
        Timer[] due;
        lock (_gate)
        {
            due = [.. _timers.Where(timer => timer.Wait <= wait)];
            _timers.RemoveAll(due.Contains);
            _rung += due.Length;
        }
        foreach (var timer in due)
        {
            timer.Ring();
        }
    }

    public override ITimer CreateTimer(
        TimerCallback callback,
        object? state,
        TimeSpan dueTime,
        TimeSpan period
    )
    {
        var timer = new Timer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>A timer that rings once.</summary>
    private sealed class Timer(TimerClock clock, TimerCallback callback, object? state) : ITimer
    {
        internal TimeSpan Due { get; private set; }

        /// <summary>What it was set to.</summary>
        internal TimeSpan Wait { get; private set; }

        internal void Ring() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._gate)
            {
                clock._timers.Remove(this);
                if (dueTime >= TimeSpan.Zero)
                {
                    (Wait, Due) = (dueTime, clock._now + dueTime);
                    clock._timers.Add(this);
                }
            }
            return true;
        }

        public void Dispose()
        {
            lock (clock._gate)
            {
                clock._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
