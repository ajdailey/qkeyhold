using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Concurrency;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Concurrency;

public sealed class WorkersTests
{
    [Fact]
    public async Task Closing_cancels_a_running_task_and_refuses_new_ones()
    {
        using var workers = new Workers(NullLogger.Instance);
        var canceled = false;
        workers.TryStart("wait", async stop =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, stop);
            }
            finally
            {
                canceled = stop.IsCancellationRequested;
            }
        });

        Assert.Empty(await workers.CloseAsync(TestSettings.Bound));

        Assert.True(canceled);
        Assert.False(workers.TryStart("late", _ => Task.CompletedTask));
    }

    [Fact]
    public async Task Closing_names_a_task_that_ignores_the_cancel()
    {
        using var workers = new Workers(NullLogger.Instance);
        var release = new TaskCompletionSource();
        workers.TryStart("stuck", _ => release.Task);

        Assert.Equal(["stuck"], await workers.CloseAsync(TimeSpan.Zero));

        release.SetResult();
    }

    [Fact]
    public async Task A_failed_task_is_logged_with_its_name()
    {
        var recent = new RecentLog();
        using var folder = new TemporaryFolder();
        using var logs = new LogHub(
            TextWriter.Null,
            LogLevel.Warning,
            recent,
            new LogFile(folder.Path, OsTraits.Current)
        );
        var warned = new TaskCompletionSource();
        recent.Warned += warned.SetResult;
        using var workers = new Workers(logs.CreateLogger("Workers"));

        workers.TryStart("broken", _ => throw new InvalidOperationException("cause"));

        await warned.Task.WaitAsync(TestSettings.Bound, TestContext.Current.CancellationToken);
        var line = Assert.Single(recent.Snapshot());
        Assert.Contains("broken", line, StringComparison.Ordinal);
        Assert.Contains("cause", line, StringComparison.Ordinal);
    }
}
