namespace QKeyhold.Kdbx.Editing;

/// <summary>The times of the model.</summary>
internal static class Clock
{
    /// <summary>Returns a time in UTC in whole seconds, all the format stores.</summary>
    internal static DateTime Seconds(DateTimeOffset time) =>
        new(time.UtcTicks - (time.UtcTicks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
}
