using Avalonia;
using QKeyhold.App.I18n;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui;
using QKeyhold.Ui.Dialogs;

namespace QKeyhold.Launcher;

/// <summary>Tells the user why the program does not start.</summary>
internal static class StartFailure
{
    /// <summary>The exit status.</summary>
    internal const int Status = 3;

    /// <summary>
    /// Writes the message to standard error, then shows it in a window for a start without a
    /// console.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="error">Standard error.</param>
    /// <param name="window">
    /// Shows the window until the user closes it; null where none can open.
    /// </param>
    /// <returns><see cref="Status"/>.</returns>
    internal static int Report(string message, TextWriter error, Action<string>? window)
    {
        error.WriteLine(message);
        try
        {
            window?.Invoke(message);
        }
        catch (Exception)
        {
            // No window can open here, for example without a display. The message is out already.
        }
        return Status;
    }

    /// <summary>
    /// Recognizes the toolkit's failure to open the X display. It has no type or code of its own, so
    /// type and text must both be exact; any other failure stays an error of the program.
    /// </summary>
    internal static bool IsMissingDisplay(Exception e) =>
        e.GetType() == typeof(Exception) && e.Message == "XOpenDisplay failed";

    /// <summary>Shows a message in a window of its own.</summary>
    internal static void ShowWindow(string message)
    {
        _ = OsTraits.Current.RefuseRemoteBuses();
        _ = OsTraits.Current.LoadAhead(QKeyholdApplication.TextLibrary);
        // The window has no field for a password, so a failure needs no word.
        using var keyboard = OsTraits.Current.SecureKeyboard.Start(_ => { });
        AppBuilder
            .Configure(() =>
                new QKeyholdApplication(
                    () => new MessageWindow(Messages.Get(UiText.StartFailedTitle), message),
                    keyboard
                )
            )
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime([]);
    }
}
