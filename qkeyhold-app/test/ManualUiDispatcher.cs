using System.Collections.Concurrent;
using QKeyhold.App.Log;
using QKeyhold.App.View;

namespace QKeyhold.App.Tests;

/// <summary>Holds posted tasks until the test, as the UI thread, runs them.</summary>
internal sealed class ManualUiDispatcher : IUiDispatcher
{
    private readonly BlockingCollection<Action> _posted = [];

    public bool IsUiThread => true;

    public void Post(string name, Action task) => _posted.Add(() => Activity.Run(name, task));

    internal UiActivity Activity { get; } = new();

    /// <summary>The number of tasks that wait.</summary>
    internal int Waiting => _posted.Count;

    /// <summary>Waits for the next task and runs it.</summary>
    internal void RunNext()
    {
        Assert.True(_posted.TryTake(out var task, TestSettings.Bound), "Nothing was posted");
        task();
    }

    /// <summary>Runs the next task.</summary>
    /// <returns>False when none waits.</returns>
    internal bool TryRunNext()
    {
        if (!_posted.TryTake(out var task))
        {
            return false;
        }
        task();
        return true;
    }

    /// <summary>Runs tasks as they come until a condition holds.</summary>
    internal void RunUntil(Func<bool> condition)
    {
        while (!condition())
        {
            RunNext();
        }
    }
}
