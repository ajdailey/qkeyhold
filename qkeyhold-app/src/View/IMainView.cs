using QKeyhold.App.About;
using QKeyhold.App.Command;
using QKeyhold.App.Config;

namespace QKeyhold.App.View;

/// <summary>The main window, as its controller sees it. Call on the UI thread.</summary>
public interface IMainView
{
    /// <summary>Raised when the user chooses a command.</summary>
    event Action<CommandId>? CommandChosen;

    /// <summary>Raised once the window has closed.</summary>
    event EventHandler? Closed;

    /// <summary>
    /// Raised when the user asks the window to close, which it then leaves to
    /// <see cref="CloseNow"/>. Not raised when the system ends the program.
    /// </summary>
    event Action? CloseRequested;

    /// <summary>The UI toolkit's name and version, for the About dialog.</summary>
    string Toolkit { get; }

    /// <summary>Sets the window title.</summary>
    /// <param name="title">The title.</param>
    void SetTitle(string title);

    /// <summary>Applies the light or dark mode to every window and marks its menu item.</summary>
    /// <param name="mode">The mode.</param>
    void SetTheme(ThemeMode mode);

    /// <summary>Sets or clears the mark of a menu item.</summary>
    /// <param name="command">The item's command.</param>
    /// <param name="marked">True to set it.</param>
    void SetMark(CommandId command, bool marked);

    /// <summary>Shows the busy cursor on the window and every window it owns, or clears it.</summary>
    /// <param name="busy">True to show it.</param>
    void SetBusy(bool busy);

    /// <summary>Shows a message in the status bar until the next one.</summary>
    /// <param name="message">The message.</param>
    void ShowNotice(string message);

    /// <summary>Shows or hides the status bar's link to new warnings in the log.</summary>
    /// <param name="shown">True to show it.</param>
    void ShowWarningMarker(bool shown);

    /// <summary>Opens the About dialog over the window.</summary>
    /// <param name="about">What it shows.</param>
    /// <param name="licenses">The license notices its Licenses button shows.</param>
    void ShowAbout(AboutInfo about, string licenses);

    /// <summary>Opens a window with read-only text.</summary>
    /// <param name="title">The window's title.</param>
    /// <param name="text">The text.</param>
    /// <param name="atEnd">True to show the end of the text first.</param>
    void ShowText(string title, string text, bool atEnd);

    /// <summary>Puts text on the clipboard.</summary>
    /// <param name="text">The text.</param>
    /// <param name="failed">
    /// Called on the UI thread when the clipboard did not take it, after the reason was logged.
    /// </param>
    void CopyText(string text, Action failed);

    /// <summary>Opens a folder in the file manager.</summary>
    /// <param name="folder">An existing folder.</param>
    /// <param name="failed">
    /// Called on the UI thread when nothing opened it, after the reason was logged.
    /// </param>
    void OpenFolder(string folder, Action failed);

    /// <summary>Opens a page in the user's browser.</summary>
    /// <param name="page">The page.</param>
    /// <param name="failed">
    /// Called on the UI thread when nothing opened it, after the reason was logged.
    /// </param>
    void OpenPage(Uri page, Action failed);

    /// <summary>Closes the window and the dialogs over it without a question.</summary>
    void CloseNow();
}
