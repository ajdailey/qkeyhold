using System.Diagnostics;
using Avalonia.Layout;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// Shares the UI thread between the layout of texts and everything else. A file can hold texts that need
/// seconds, and a lock has to come in between. A control asks before each text; when the turn is over, it
/// leaves the text out and is measured again in the next one.
/// </summary>
internal static class TextTurn
{
    /// <summary>The time after which no further text is laid out in a turn.</summary>
    internal static readonly TimeSpan Length = TimeSpan.FromMilliseconds(10);

    private static readonly HashSet<Layoutable> _waiting = [];
    private static bool _runs;
    private static long _start;

    /// <summary>Whether a control waits for the next turn.</summary>
    internal static bool IsAwaited => _waiting.Count > 0;

    /// <summary>Asks for time. The first text of a turn always gets it, so each turn gets on.</summary>
    /// <param name="owner">What to measure again when there is none.</param>
    internal static bool HasTime(Layoutable owner)
    {
        if (!_runs)
        {
            (_runs, _start) = (true, Stopwatch.GetTimestamp());
            AvaloniaUiDispatcher.WhenIdle(End);
            return true;
        }
        if (Stopwatch.GetElapsedTime(_start) < Length)
        {
            return true;
        }
        _waiting.Add(owner);
        return false;
    }

    private static void End()
    {
        _runs = false;
        Layoutable[] waiting = [.. _waiting];
        _waiting.Clear();
        foreach (var each in waiting)
        {
            each.InvalidateMeasure();
        }
    }
}
