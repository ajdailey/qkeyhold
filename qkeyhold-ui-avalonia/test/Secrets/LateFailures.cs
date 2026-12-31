using Avalonia.Threading;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>Counts the failures that reach the handler of the application, until it is disposed.</summary>
internal sealed class LateFailures : IDisposable
{
    internal LateFailures() => Dispatcher.UIThread.UnhandledException += Take;

    internal int Count { get; private set; }

    public void Dispose() => Dispatcher.UIThread.UnhandledException -= Take;

    private void Take(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Count++;
        e.Handled = true;
    }
}
