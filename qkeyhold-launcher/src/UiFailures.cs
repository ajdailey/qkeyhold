using Microsoft.Extensions.Logging;
using QKeyhold.Core.Logging;

namespace QKeyhold.Launcher;

/// <summary>
/// Decides whether the program goes on after an exception escaped an event on the UI thread. It
/// does, with an error in the log, unless failures repeat faster than <see cref="Limit"/> in
/// <see cref="Window"/>, as a view that fails on every paint does.
/// </summary>
/// <param name="log">Receives each failure, without its message: a view has texts of a database at hand.</param>
/// <param name="clock">Supplies the time.</param>
internal sealed class UiFailures(ILogger log, TimeProvider clock)
{
    /// <summary>The failures allowed within <see cref="Window"/>.</summary>
    internal const int Limit = 10;

    /// <summary>The time the failures are counted over.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromSeconds(1);

    private readonly Queue<long> _times = [];

    /// <summary>Logs a failure.</summary>
    /// <param name="failure">The exception.</param>
    /// <returns>False when the program must end.</returns>
    internal bool Continue(Exception failure)
    {
        log.LogError(FailureText.Quiet(failure), "Unhandled exception on the UI thread");
        var now = clock.GetTimestamp();
        while (_times.Count > 0 && clock.GetElapsedTime(_times.Peek(), now) > Window)
        {
            _times.Dequeue();
        }
        _times.Enqueue(now);
        return _times.Count <= Limit;
    }
}
