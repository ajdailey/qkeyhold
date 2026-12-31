namespace QKeyhold.Kdbx.Editing;

/// <summary>The times of the model.</summary>
internal static class Clock
{
    /// <summary>Returns a time in UTC in whole seconds, all the format stores.</summary>
    internal static DateTime Seconds(DateTimeOffset time) =>
        new(time.UtcTicks - (time.UtcTicks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);

    /// <summary>Returns the whole second after a time, or the last one of the calendar.</summary>
    internal static DateTime Next(DateTime time)
    {
        var whole = time.Ticks - (time.Ticks % TimeSpan.TicksPerSecond);
        var hasNext = whole <= DateTime.MaxValue.Ticks - TimeSpan.TicksPerSecond;
        return new(hasNext ? whole + TimeSpan.TicksPerSecond : whole, DateTimeKind.Utc);
    }
}
