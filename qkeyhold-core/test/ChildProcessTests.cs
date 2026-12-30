using System.Diagnostics;
using Xunit.Sdk;

namespace QKeyhold.Core.Tests;

/// <summary>What a test shows of a child process that fails it.</summary>
public sealed class ChildProcessTests
{
    private const string _folderName = "QKEYHOLD_TEST_CHILD_FOLDER";

    /// <summary>Runs only when named, by the test below. The watchdog ends it if nothing else does.</summary>
    [Fact(Explicit = true)]
    public void Hangs()
    {
        using var never = new ManualResetEvent(false);
        never.WaitOne();
    }

    [Fact(Explicit = true)]
    public void Hangs_with_a_child()
    {
        using (var output = Console.OpenStandardOutput())
        {
            output.Write("mock output\n"u8);
        }
        // It holds the output of this process open.
        using var child = Process.Start(
            ChildTest.Program(typeof(ChildProcessTests), nameof(Hangs))
        );
        var folder = Environment.GetEnvironmentVariable(_folderName)!;
        File.WriteAllText(Path.Combine(folder, "started"), "");
        Hangs();
    }

    [Fact(Explicit = true)]
    public void Ends() { }

    [Fact]
    public async Task A_process_past_its_limit_ends_with_its_children_and_shows_its_output()
    {
        using var folder = new TemporaryFolder();
        using var limit = new CancellationTokenSource();
        var start = ChildTest.Program(typeof(ChildProcessTests), nameof(Hangs_with_a_child));
        start.Environment[_folderName] = folder.Path;
        var temp = Directory.CreateDirectory(folder.File("temp"));
        start.Environment["TMPDIR"] = temp.FullName;
        var run = ChildProcess.RunAsync(start, limit.Token);
        FailException failure;
        try
        {
            await Wait.Until(() => File.Exists(folder.File("started")));
        }
        finally
        {
            await limit.CancelAsync();
            failure = await Assert.ThrowsAsync<FailException>(() => run);
        }

        Assert.Contains("still running: ", failure.Message, StringComparison.Ordinal);
        // Read to its end, which a child left behind would hold back.
        Assert.Contains("mock output\n", failure.Message, StringComparison.Ordinal);
        // Nothing for a debugger, which only a process that ends by itself removes. Windows does not use the variable.
        Assert.Empty(temp.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task A_process_that_ends_before_the_event_shows_its_output()
    {
        await using var child = ChildProcess.Start(
            ChildTest.Program(typeof(ChildProcessTests), nameof(Ends))
        );

        var failure = await Assert.ThrowsAsync<FailException>(() =>
            child.Until(new TaskCompletionSource().Task)
        );

        Assert.Contains("exit code 0: ", failure.Message, StringComparison.Ordinal);
        Assert.Contains("Total: 1", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_process_ends_when_it_is_disposed()
    {
        Process process;
        await using (
            var child = ChildProcess.Start(
                ChildTest.Program(typeof(ChildProcessTests), nameof(Hangs))
            )
        )
        {
            process = Process.GetProcessById(child.Id);
        }

        using (process)
        {
            await process.WaitForExitAsync(CancellationToken.None).Bounded();
        }
    }

    /// <summary>The watchdog would end the test before the failure shows anything.</summary>
    [Fact]
    public void The_bound_of_a_process_is_between_that_of_an_event_and_the_watchdog() =>
        Assert.InRange(
            TestSettings.ProcessBound,
            TestSettings.Bound + TimeSpan.FromTicks(1),
            TestSettings.HangLimit - TimeSpan.FromTicks(1)
        );
}
