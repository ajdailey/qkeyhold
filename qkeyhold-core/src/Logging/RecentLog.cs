namespace QKeyhold.Core.Logging;

/// <summary>The last log lines, for Show Log. Callable from any thread.</summary>
public sealed class RecentLog
{
    /// <summary>The number of records kept.</summary>
    public const int Capacity = 500;

    /// <summary>The length a record is cut at.</summary>
    public const int MaxLength = 2000;

    private readonly Lock _lock = new();
    private readonly Queue<string> _lines = [];

    /// <summary>Raised on the logging thread after a warning or an error was added.</summary>
    public event Action? Warned;

    /// <summary>Adds a record.</summary>
    /// <param name="line">The formatted record.</param>
    /// <param name="warning">True for a warning or an error.</param>
    public void Add(string line, bool warning)
    {
        lock (_lock)
        {
            if (_lines.Count == Capacity)
            {
                _lines.Dequeue();
            }
            _lines.Enqueue(Cut(line));
        }
        if (warning)
        {
            Warned?.Invoke();
        }
    }

    /// <summary>Cuts a record, but not within a character of two units.</summary>
    private static string Cut(string line) =>
        line.Length <= MaxLength ? line
        : char.IsHighSurrogate(line[MaxLength - 1]) ? line[..(MaxLength - 1)]
        : line[..MaxLength];

    /// <summary>Returns the records, oldest first.</summary>
    public IReadOnlyList<string> Snapshot()
    {
        lock (_lock)
        {
            return [.. _lines];
        }
    }
}
