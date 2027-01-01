using System.Runtime.InteropServices;

namespace QKeyhold.Core.Util.Os;

/// <summary>
/// Linux and macOS: measures with a clock that goes on while the computer sleeps. The one .NET uses stands
/// still then. Everything else is as in the system's provider.
/// </summary>
/// <param name="clock">The number of the clock.</param>
internal sealed class SleepClock(int clock) : TimeProvider
{
    private const long _second = 1_000_000_000;

    /// <inheritdoc/>
    public override long TimestampFrequency => _second;

    /// <summary>Returns a provider for a clock, or that of the system when there is no such clock.</summary>
    /// <param name="clock">The number of the clock.</param>
    internal static TimeProvider Create(int clock) =>
        UnixCalls.GetTime(clock, out _) == 0 ? new SleepClock(clock) : System;

    /// <inheritdoc/>
    public override long GetTimestamp() =>
        UnixCalls.GetTime(clock, out var time) == 0
            ? (time.Seconds * _second) + time.Nanoseconds
            : throw new InvalidOperationException($"error {Marshal.GetLastPInvokeError()}");
}
