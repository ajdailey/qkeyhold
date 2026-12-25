using System.Diagnostics;
using System.Reflection;
using Xunit.Sdk;
using Xunit.v3;

[assembly: TestFramework(typeof(HangWatchdog))]

namespace QKeyhold.Testing;

/// <summary>
/// Ends the test process when a test hangs, and names the test. A test counts from before its class
/// is created until it is disposed. The check has a thread of its own, so it also works while the
/// thread pool and the UI thread are blocked. Linked into every test project.
/// </summary>
public sealed class HangWatchdog : XunitTestFramework
{
    /// <summary>The time the report has to reach the runner.</summary>
    private static readonly TimeSpan _grace = TimeSpan.FromSeconds(5);

    /// <inheritdoc/>
    protected override ITestFrameworkExecutor CreateExecutor(Assembly assembly) =>
        new Executor(new XunitTestAssembly(assembly, null, assembly.GetName().Version));

    private static void Watch(RunningTests tests, IMessageSink sink)
    {
        string? report;
        while ((report = tests.Overdue()) is null)
        {
            Thread.Sleep(TimeSpan.FromSeconds(1));
        }
        // The runner shows no error output of a process that ends early, but it shows this.
        sink.OnMessage(ErrorMessage.FromException(new TimeoutException(report)));
        Thread.Sleep(_grace);
        // Runs no exit handler, which could wait for the test that hangs, and writes no dump.
        Process.GetCurrentProcess().Kill();
    }

    private sealed class Executor(IXunitTestAssembly assembly)
        : XunitTestFrameworkExecutor(assembly)
    {
        public override ValueTask RunTestCases(
            IReadOnlyCollection<IXunitTestCase> testCases,
            IMessageSink executionMessageSink,
            ITestFrameworkExecutionOptions executionOptions,
            CancellationToken cancellationToken
        )
        {
            var tests = new RunningTests(TestSettings.HangLimit, TimeProvider.System);
            new Thread(() => Watch(tests, executionMessageSink))
            {
                IsBackground = true,
                Name = "hang-watchdog",
            }.Start();
            return base.RunTestCases(
                testCases,
                new Sink(executionMessageSink, tests),
                executionOptions,
                cancellationToken
            );
        }
    }

    private sealed class Sink(IMessageSink next, RunningTests tests) : IMessageSink
    {
        public bool OnMessage(IMessageSinkMessage message)
        {
            switch (message)
            {
                case ITestStarting test:
                    tests.Start(test.TestUniqueID, test.TestDisplayName);
                    break;
                case ITestFinished test:
                    tests.End(test.TestUniqueID);
                    break;
            }
            return next.OnMessage(message);
        }
    }
}

/// <summary>The tests in progress. Callable from any thread.</summary>
/// <param name="limit">The longest time a test may take.</param>
/// <param name="clock">Measures the time.</param>
internal sealed class RunningTests(TimeSpan limit, TimeProvider clock)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, (string Name, long Since)> _running = [];

    internal void Start(string id, string name)
    {
        lock (_lock)
        {
            _running[id] = (name, clock.GetTimestamp());
        }
    }

    internal void End(string id)
    {
        lock (_lock)
        {
            _running.Remove(id);
        }
    }

    /// <summary>Names the tests past the limit, or returns null when there are none.</summary>
    internal string? Overdue()
    {
        lock (_lock)
        {
            var late = _running
                .Values.Where(test => clock.GetElapsedTime(test.Since) >= limit)
                .Select(test => test.Name)
                .ToList();
            return late.Count == 0
                ? null
                : $"HANG: still running after {limit.TotalSeconds:0} s: {string.Join(", ", late)}";
        }
    }
}
