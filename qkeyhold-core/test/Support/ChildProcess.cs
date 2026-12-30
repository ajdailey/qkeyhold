using System.Diagnostics;

namespace QKeyhold.Testing;

/// <summary>
/// A process that a test starts, with no input. A failed wait shows its exit code, its time and what it wrote. Dispose
/// ends it with all it has started.
/// </summary>
internal sealed class ChildProcess : IAsyncDisposable
{
    private readonly long _since = Stopwatch.GetTimestamp();
    private readonly string _name;
    private readonly Process _process;
    private readonly Task<string> _output;
    private readonly Task<string> _errors;

    /// <summary>The process has ended and its output is read. A child that lives on can hold the output open.</summary>
    private readonly Task _end;

    private ChildProcess(ProcessStartInfo start)
    {
        start.RedirectStandardInput = true;
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        // Its runtime would leave the socket and pipes for a debugger in the temp folder when a test ends it.
        start.Environment["DOTNET_EnableDiagnostics"] = "0";
        _name = Path.GetFileName(start.FileName);
        _process = Process.Start(start)!;
        // From the start: a process waits once a pipe that nobody reads is full.
        _output = _process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        _errors = _process.StandardError.ReadToEndAsync(CancellationToken.None);
        _end = Task.WhenAll(_output, _errors, _process.WaitForExitAsync(CancellationToken.None));
        _process.StandardInput.Close();
    }

    internal int Id => _process.Id;

    internal static ChildProcess Start(ProcessStartInfo start) => new(start);

    /// <summary>Runs a process to its end.</summary>
    /// <param name="start">What to run; the pipes are set here.</param>
    /// <param name="limit">Ends the wait; <see cref="TestSettings.ProcessBound"/> does too.</param>
    internal static async Task<(int Code, string Output, string Errors)> RunAsync(
        ProcessStartInfo start,
        CancellationToken limit = default
    )
    {
        await using var child = new ChildProcess(start);
        await child.WaitAsync(child._end, TestSettings.ProcessBound, limit);
        return (child._process.ExitCode, await child._output, await child._errors);
    }

    /// <summary>Waits for an event the process causes, which it must not end before.</summary>
    internal async Task Until(Task happened)
    {
        var first = Task.WhenAny(happened, _end);
        await WaitAsync(first, TestSettings.Bound, CancellationToken.None);
        if (await first != happened)
        {
            await FailAsync("ended too early");
        }
        await happened;
    }

    /// <inheritdoc cref="Until(Task)"/>
    internal async Task<T> Until<T>(Task<T> happened)
    {
        await Until((Task)happened);
        return await happened;
    }

    public async ValueTask DisposeAsync()
    {
        using (_process)
        {
            await KillAsync();
        }
    }

    private async Task WaitAsync(Task task, TimeSpan bound, CancellationToken limit)
    {
        using var either = CancellationTokenSource.CreateLinkedTokenSource(
            limit,
            TestContext.Current.CancellationToken
        );
        try
        {
            await task.WaitAsync(bound, either.Token);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            await FailAsync("is not done");
        }
    }

    private async Task FailAsync(string what)
    {
        var state = _process.HasExited ? $"exit code {_process.ExitCode}" : "still running";
        var time = Stopwatch.GetElapsedTime(_since);
        await KillAsync();
        var texts = Task.WhenAll(_output, _errors);
        // A process whose parent has ended is outside of the tree, and can hold the output open.
        var text =
            await Task.WhenAny(texts, Task.Delay(TestSettings.Bound, CancellationToken.None))
            == texts
                ? string.Concat(await texts)
                : "its output is still open";
        Assert.Fail($"{_name} {what} after {time}, {state}: {text}");
    }

    private async Task KillAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
        }
        await _process
            .WaitForExitAsync(CancellationToken.None)
            .WaitAsync(TestSettings.Bound, CancellationToken.None);
    }
}
