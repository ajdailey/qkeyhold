using QKeyhold.App.Command;
using QKeyhold.App.Config;

namespace QKeyhold.App.View;

/// <summary>What the user chooses a file for.</summary>
public enum FileChoice
{
    /// <summary>A database to open: <c>.kdbx</c>, or any file.</summary>
    Database,

    /// <summary>A key file, whose name can have any ending.</summary>
    KeyFile,
}

/// <summary>A database opened before.</summary>
/// <param name="Name">The file name.</param>
/// <param name="Folder">The folder when another one in the list has the same name, else null.</param>
public sealed record RecentFile(string Name, string? Folder);

/// <summary>
/// The databases of the main window: tabs, recent files and layout. Call on the UI thread. Without a tab the
/// view shows the recent files alone.
/// </summary>
public interface IDatabasesView
{
    /// <summary>Raised with the place of the recent file the user chooses.</summary>
    event Action<int>? RecentChosen;

    /// <summary>Raised when the user selects a tab, not after <see cref="SelectTab"/>.</summary>
    event Action<IDatabaseView>? TabSelected;

    /// <summary>Raised when the user closes a tab, which stays until <see cref="RemoveTab"/>.</summary>
    event Action<IDatabaseView>? TabCloseRequested;

    /// <summary>Raised when the user has moved a divider or the edge of a column.</summary>
    event Action<LayoutSettings>? LayoutChanged;

    /// <summary>
    /// Raised when the window is minimized, where possible before it is, and then once more. Also raised before a
    /// dialog, a question or a window to choose a file shows.
    /// </summary>
    event Action? Minimized;

    /// <summary>Adds a tab behind the others without selecting it.</summary>
    IDatabaseView AddTab();

    /// <summary>Removes a tab. The controller selects another one then.</summary>
    /// <param name="tab">The tab.</param>
    void RemoveTab(IDatabaseView tab);

    /// <summary>Selects a tab.</summary>
    /// <param name="tab">The tab.</param>
    void SelectTab(IDatabaseView tab);

    /// <summary>Shows the recent files.</summary>
    /// <param name="files">The files, the last one opened first.</param>
    void ShowRecent(IReadOnlyList<RecentFile> files);

    /// <summary>Applies layout, sizes and column widths.</summary>
    /// <param name="layout">The layout.</param>
    void SetLayout(LayoutSettings layout);

    /// <summary>Enables a menu item and its shortcut, or disables both.</summary>
    /// <param name="command">The command.</param>
    /// <param name="enabled">True to enable it.</param>
    void SetEnabled(CommandId command, bool enabled);

    /// <summary>Lets the user choose a file that exists.</summary>
    /// <param name="choice">What for.</param>
    /// <param name="chosen">
    /// Called with the full path; not when the user cancels or after <see cref="DropChoice"/>.
    /// </param>
    void ChooseFile(FileChoice choice, Action<string> chosen);

    /// <summary>
    /// Ends the choice of a file. The window of the system can stay open; what the user chooses there is
    /// answered with a notice.
    /// </summary>
    void DropChoice();

    /// <summary>
    /// Shows a short text in the middle of the window and tells it to a screen reader once. It takes no
    /// clicks, no keys and no focus.
    /// </summary>
    /// <param name="text">The text, which has nothing of a database.</param>
    /// <param name="isFailure">Whether it tells of a failure.</param>
    void ShowOverlay(string text, bool isFailure);

    /// <summary>Takes the text away.</summary>
    /// <param name="atOnce">False to let it fade.</param>
    void HideOverlay(bool atOnce);
}
