using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.Util;

namespace QKeyhold.Core.Logging;

/// <summary>
/// The logger factory: formats each record once and writes it to standard error, the recent lines
/// and, while open, the debug log file. Callable from any thread.
/// </summary>
/// <param name="error">Standard error.</param>
/// <param name="level">The level the user asked for on standard error.</param>
/// <param name="recent">Keeps the lines Show Log shows.</param>
/// <param name="file">The debug log file.</param>
public sealed class LogHub(TextWriter error, LogLevel level, RecentLog recent, LogFile file)
    : ILoggerFactory
{
    /// <summary>The length a message, and each line of an exception, is cut at.</summary>
    internal const int LongestLine = 4096;

    /// <summary>The length an exception is cut at.</summary>
    internal const int LongestException = 64 * 1024;

    private const string _indent = "    ";

    private readonly TextWriter _error = TextWriter.Synchronized(error);
    private readonly LogLevel _recentLevel = Finer(level, LogLevel.Information);
    private readonly LogLevel _fileLevel = Finer(level, LogLevel.Debug);

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new HubLogger(this, categoryName);

    /// <summary>Not supported: the destinations are fixed.</summary>
    /// <param name="provider">Unused.</param>
    /// <exception cref="NotSupportedException">Always.</exception>
    public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();

    /// <summary>Closes the debug log file.</summary>
    public void Dispose() => file.Close();

    /// <summary>Reports whether any destination takes a level.</summary>
    /// <param name="record">The level.</param>
    public bool IsEnabled(LogLevel record) =>
        record != LogLevel.None
        && (record >= level || record >= _recentLevel || (file.IsOpen && record >= _fileLevel));

    /// <summary>
    /// Formats a record: time, level, thread, category and message, then the exception. Untrusted
    /// text cannot imitate a record: an unsafe character, a line end in the message included,
    /// becomes <c>_</c>, and each line of the exception is indented. <c>...</c> marks a cut.
    /// </summary>
    internal static string Format(
        DateTime time,
        LogLevel level,
        int thread,
        string category,
        string message,
        Exception? exception
    )
    {
        var line = new StringBuilder()
            .Append(time.ToString("yyyy-MM-dd HH:mm:ss,fff", CultureInfo.InvariantCulture))
            .Append(' ')
            .Append(Name(level).PadRight(5))
            .Append(CultureInfo.InvariantCulture, $" [{thread}] {category} - ")
            .Append(Clean(message));
        if (exception?.ToString() is { } details)
        {
            foreach (
                var part in Cut(details, LongestException).ReplaceLineEndings("\n").Split('\n')
            )
            {
                line.Append(Environment.NewLine).Append(_indent).Append(Clean(part));
            }
        }
        return line.ToString();
    }

    private static string Clean(string text) =>
        // After the cut, as it can leave half a character.
        HostText.Clean(Cut(text, LongestLine), new(int.MaxValue, Replacement: '_'));

    private static string Cut(string text, int length) =>
        text.Length > length ? text[..length] + "..." : text;

    private static string Name(LogLevel level) =>
        level switch
        {
            LogLevel.Trace => "TRACE",
            LogLevel.Debug => "DEBUG",
            LogLevel.Information => "INFO",
            LogLevel.Warning => "WARN",
            _ => "ERROR",
        };

    private static LogLevel Finer(LogLevel a, LogLevel b) => a < b ? a : b;

    private void Write(LogLevel record, string category, string message, Exception? exception)
    {
        var line = Format(
            DateTime.Now,
            record,
            Environment.CurrentManagedThreadId,
            category,
            message,
            exception
        );
        if (record >= level)
        {
            _error.WriteLine(line);
        }
        if (record >= _fileLevel)
        {
            file.Write(line);
        }
        if (record >= _recentLevel)
        {
            recent.Add(line, record >= LogLevel.Warning);
        }
    }

    private sealed class HubLogger(LogHub hub, string category) : ILogger
    {
        private readonly string _category = category[(category.LastIndexOf('.') + 1)..];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => hub.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            if (IsEnabled(logLevel))
            {
                hub.Write(logLevel, _category, formatter(state, exception), exception);
            }
        }
    }
}
