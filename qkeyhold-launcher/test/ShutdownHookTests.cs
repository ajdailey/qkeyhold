using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Concurrency;

namespace QKeyhold.Launcher.Tests;

public sealed class ShutdownHookTests : IDisposable
{
    private readonly Workers _workers = new(NullLogger.Instance);
    private readonly TaskCompletionSource<int> _exit = new();
    private int _quits;

    public void Dispose() => _workers.Dispose();

    [Fact]
    public async Task A_window_that_closes_ends_the_wait_without_a_forced_exit()
    {
        using var hook = Create(TestSettings.Bound);

        hook.Request("SIGTERM");
        hook.Request("SIGTERM");
        Assert.Empty(await _workers.CloseAsync(TestSettings.Bound));

        Assert.Equal(1, _quits);
        Assert.False(_exit.Task.IsCompleted);
    }

    [Fact]
    public async Task A_window_that_stays_open_is_ended_after_the_bound()
    {
        using var hook = Create(TimeSpan.Zero);

        hook.Request("SIGTERM");

        Assert.Equal(ShutdownHook.ForcedStatus, await _exit.Task.Bounded());
        Assert.Empty(await _workers.CloseAsync(TestSettings.Bound));
    }

    private ShutdownHook Create(TimeSpan bound) =>
        new(_workers, () => _quits++, _exit.SetResult, NullLogger.Instance, bound);
}
