using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.Concurrency;

namespace QKeyhold.Launcher;

/// <summary>
/// Turns a request of the system to end the program (a termination signal, a closed console) into
/// an ordered quit: the window closes, running saves finish and the log closes. When the UI thread
/// does not close the window within <see cref="Bound"/>, the program ends anyway.
/// </summary>
/// <param name="workers">Runs the wait; an ordered quit cancels it.</param>
/// <param name="quit">Posts the quit to the UI thread and returns at once.</param>
/// <param name="exit">Ends the process with a status.</param>
/// <param name="log">Receives the request and a forced end.</param>
/// <param name="bound">The longest wait for the quit to begin.</param>
internal sealed class ShutdownHook(
    Workers workers,
    Action quit,
    Action<int> exit,
    ILogger log,
    TimeSpan bound
) : IDisposable
{
    /// <summary>The default longest wait.</summary>
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(3);

    /// <summary>The exit status of a forced end.</summary>
    internal const int ForcedStatus = 4;

    private readonly List<PosixSignalRegistration> _registrations = [];
    private int _requested;

    /// <summary>Starts listening. Windows reports a closed console and a shutdown the same way.</summary>
    internal void Register()
    {
        foreach (
            var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP }
        )
        {
            _registrations.Add(PosixSignalRegistration.Create(signal, context =>
                {
                    // Without this the runtime ends the process at once.
                    context.Cancel = true;
                    Request(context.Signal.ToString());
                }));
        }
    }

    /// <summary>Starts the quit; a repeated request does nothing. Callable from any thread.</summary>
    /// <param name="reason">Names the request in the log.</param>
    internal void Request(string reason)
    {
        if (Interlocked.Exchange(ref _requested, 1) == 1)
        {
            return;
        }
        log.LogInformation("Closing on {Reason}", reason);
        workers.TryStart("shutdown-bound", async stop =>
        {
            await Task.Delay(bound, stop);
            log.LogWarning("The window did not close; ending the program");
            exit(ForcedStatus);
        });
        quit();
    }

    /// <summary>Stops listening.</summary>
    public void Dispose() => _registrations.ForEach(registration => registration.Dispose());
}
