using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using QKeyhold.App.Log;

namespace QKeyhold.App.Tests.Log;

public sealed class EventLoopWatchdogTests : IDisposable
{
    private readonly BlockingCollection<string> _lines = [];
    private readonly Services _services = new();

    public void Dispose()
    {
        // Ends the watchdog before the collection it writes to.
        _services.Dispose();
        _lines.Dispose();
    }

    [Fact]
    public void A_stall_names_the_operation_and_then_the_whole_delay()
    {
        var log = new CollectingLogger(_lines);
        var watchdog = new EventLoopWatchdog(
            _services.Ui,
            _services.App.Activity,
            log,
            EventLoopWatchdog.DefaultInterval,
            TimeSpan.FromMilliseconds(1)
        );

        _services.App.Activity.Run("SlowCommand", () =>
        {
            Assert.True(watchdog.Start(_services.App.Workers));
            Assert.Matches(
                @"^Warning UI thread stalled for \d+ ms in SlowCommand \(\d+ ms\)$",
                Next()
            );
        });
        _services.Ui.RunNext();

        Assert.StartsWith("Information UI thread responded", Next(), StringComparison.Ordinal);
    }

    private string Next()
    {
        Assert.True(_lines.TryTake(out var line, TestSettings.Bound), "Nothing was logged");
        return line;
    }

    private sealed class CollectingLogger(BlockingCollection<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => lines.Add($"{logLevel} {formatter(state, exception)}");
    }
}
