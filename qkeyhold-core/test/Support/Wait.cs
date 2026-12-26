using System.Runtime.CompilerServices;

namespace QKeyhold.Testing;

/// <summary>Waits for an effect that raises no event, with the shared bound.</summary>
internal static class Wait
{
    /// <summary>Polls a condition until it holds.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="what">What is awaited, for the failure; the condition by default.</param>
    internal static Task Until(
        Func<bool> condition,
        [CallerArgumentExpression(nameof(condition))] string what = ""
    ) => Until(() => Task.FromResult(condition()), () => what);

    /// <summary>Polls a condition until it holds.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="what">What is awaited, for the failure; the condition by default.</param>
    internal static Task Until(
        Func<Task<bool>> condition,
        [CallerArgumentExpression(nameof(condition))] string what = ""
    ) => Until(condition, () => what);

    /// <summary>Polls a condition until it holds.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="what">Describes what is awaited, once the time is up.</param>
    /// <param name="before">Runs before each pause.</param>
    internal static async Task Until(
        Func<Task<bool>> condition,
        Func<string> what,
        Action? before = null
    )
    {
        var end = DateTime.UtcNow + TestSettings.Bound;
        while (!await condition())
        {
            if (DateTime.UtcNow >= end)
            {
                Assert.Fail($"Waited {TestSettings.Bound} for {what()}");
            }
            before?.Invoke();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Waits for a task.</summary>
    /// <param name="task">The task.</param>
    /// <param name="bound">The longest wait; the shared bound by default.</param>
    internal static Task Bounded(this Task task, TimeSpan? bound = null) =>
        task.WaitAsync(bound ?? TestSettings.Bound, TestContext.Current.CancellationToken);

    /// <summary>Waits for a task and returns its result.</summary>
    /// <param name="task">The task.</param>
    /// <param name="bound">The longest wait; the shared bound by default.</param>
    internal static Task<T> Bounded<T>(this Task<T> task, TimeSpan? bound = null) =>
        task.WaitAsync(bound ?? TestSettings.Bound, TestContext.Current.CancellationToken);
}
