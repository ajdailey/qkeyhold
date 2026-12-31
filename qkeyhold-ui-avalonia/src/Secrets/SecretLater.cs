using System.Runtime.ExceptionServices;

namespace QKeyhold.Ui.Secrets;

/// <summary>Runs something once the current event of the toolkit is over.</summary>
internal static class SecretLater
{
    /// <summary>
    /// Runs an action. Its failure reaches the application's handler, which a timer of the toolkit
    /// would not tell.
    /// </summary>
    /// <param name="action">The action, without a secret in it.</param>
    internal static void Run(Action action)
    {
        if (SynchronizationContext.Current is { } thread)
        {
            thread.Post(_ => action(), null);
        }
        else
        {
            // The UI loop has ended.
            action();
        }
    }

    /// <summary>Passes a failure of the owner's handler on where nobody awaits the caller.</summary>
    /// <param name="failure">The failure.</param>
    internal static void Throw(Exception failure)
    {
        var kept = ExceptionDispatchInfo.Capture(failure);
        Run(kept.Throw);
    }
}
