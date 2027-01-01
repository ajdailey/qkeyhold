using Avalonia.Threading;
using QKeyhold.App.Log;
using QKeyhold.App.View;

namespace QKeyhold.Ui;

/// <summary>Posts to the Avalonia UI thread; nothing else in QKeyhold does.</summary>
/// <param name="activity">The trail of UI operations.</param>
public sealed class AvaloniaUiDispatcher(UiActivity activity) : IUiDispatcher
{
    /// <inheritdoc/>
    public bool IsUiThread => Dispatcher.UIThread.CheckAccess();

    /// <inheritdoc/>
    public void Post(string name, Action task) =>
        Dispatcher.UIThread.Post(() => activity.Run(name, task));

    /// <summary>Runs something once the keys, the mouse and the picture that wait have had their turn.</summary>
    /// <param name="task">What to run.</param>
    internal static void WhenIdle(Action task) =>
        Dispatcher.UIThread.Post(task, DispatcherPriority.Background);

    /// <summary>Handles exceptions that escape an event on the UI thread.</summary>
    /// <param name="handle">Returns true to keep the program running.</param>
    public static void OnFailure(Func<Exception, bool> handle) =>
        Dispatcher.UIThread.UnhandledException += (_, failure) =>
            failure.Handled = handle(failure.Exception);
}
