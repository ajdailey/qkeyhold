namespace QKeyhold.App.Controller;

/// <summary>
/// A time limit that also ends while the computer sleeps. The clock for measuring stands still then on some
/// systems, and the clock of the day can be set back: what comes first counts.
/// </summary>
/// <param name="clock">Tells both times.</param>
/// <param name="limit">How long it lasts.</param>
internal sealed class Deadline(TimeProvider clock, TimeSpan limit)
{
    private readonly long _start = clock.GetTimestamp();
    private readonly DateTimeOffset _day = clock.GetUtcNow();

    /// <summary>What is left, or zero.</summary>
    internal TimeSpan Left
    {
        get
        {
            var (measured, ofDay) = (clock.GetElapsedTime(_start), clock.GetUtcNow() - _day);
            var left = limit - (measured > ofDay ? measured : ofDay);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>Whether the time is over.</summary>
    internal bool HasPassed => Left == TimeSpan.Zero;
}
