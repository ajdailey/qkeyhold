using QKeyhold.Core.Security;

namespace QKeyhold.App.View;

/// <summary>What the tab of a database shows.</summary>
public enum TabState
{
    /// <summary>The form to unlock it.</summary>
    Locked,

    /// <summary>The same form while the database opens.</summary>
    Unlocking,

    /// <summary>Groups, entries and details.</summary>
    Open,
}

/// <summary>A tab.</summary>
/// <param name="Name">The file name without <c>.kdbx</c>.</param>
/// <param name="Folder">The folder, which tells two files of one name apart.</param>
/// <param name="State">What it shows.</param>
/// <param name="WasOpen">
/// False until the database was open once. The start page can then show the recent files beside the form.
/// </param>
public sealed record TabHeader(string Name, string Folder, TabState State, bool WasOpen);

/// <summary>The form that unlocks a database. The view adds the field for the password.</summary>
/// <param name="Title">The title.</param>
/// <param name="Folder">The folder of the file.</param>
/// <param name="KeyFile">The name of the chosen key file, or null.</param>
/// <param name="Failure">Why the last try failed and what to do, or null.</param>
/// <param name="IsWorking">
/// True while the database opens: the form shows progress and Cancel, and takes nothing else.
/// </param>
public sealed record UnlockForm(
    string Title,
    string Folder,
    string? KeyFile,
    string? Failure,
    bool IsWorking
);

/// <summary>
/// The tab of one database, as its controller sees it. Call on the UI thread. An event raises nothing after
/// the tab was removed.
/// </summary>
/// <remarks>
/// A lock calls <see cref="ClearDetails"/>, <see cref="ClearEntries"/>, <see cref="ClearGroups"/>,
/// <see cref="ClearSearch"/> and <see cref="ClearPassword"/>, then <see cref="ShowUnlock"/>. Each of them drops every string and every row
/// the view has, realized ones and tooltips included.
/// </remarks>
public interface IDatabaseView
{
    /// <summary>Raised when the user sends the form.</summary>
    event Action? UnlockRequested;

    /// <summary>Raised when the user cancels the opening.</summary>
    event Action? UnlockCanceled;

    /// <summary>Raised when the user wants to choose a key file.</summary>
    event Action? KeyFileRequested;

    /// <summary>Raised when the user removes the chosen key file.</summary>
    event Action? KeyFileRemoved;

    /// <summary>Raised with the row of the group the user selects.</summary>
    event Action<int>? GroupSelected;

    /// <summary>Raised with the row of a group to open or close.</summary>
    event Action<int>? GroupToggled;

    /// <summary>
    /// Raised with the row of a group to go to the one it is in. <see cref="ShowGroups"/> then selects that one.
    /// </summary>
    event Action<int>? GroupLeft;

    /// <summary>Raised with the row of the entry the user selects.</summary>
    event Action<int>? EntrySelected;

    /// <summary>Raised when the user chooses the header of a column.</summary>
    event Action<EntryColumn>? SortRequested;

    /// <summary>
    /// Raised when the user changes the search. A blank text ends it. Not raised by <see cref="ClearSearch"/>.
    /// </summary>
    event Action<SearchForm>? SearchChanged;

    /// <summary>Raised when the user wants a copy of a field of the selected entry.</summary>
    event Action<FieldPlace>? CopyRequested;

    /// <summary>Raised with row and column when the user wants a copy of a cell.</summary>
    event Action<int, EntryColumn>? CellCopyRequested;

    /// <summary>Raised when the user wants to see a hidden field of the selected entry, or to hide it again.</summary>
    event Action<FieldPlace>? ShowRequested;

    /// <summary>Shows name and state of the tab.</summary>
    /// <param name="header">What to show.</param>
    void SetHeader(TabHeader header);

    /// <summary>Shows the form in place of the database, or changes it. The password stays as it is.</summary>
    /// <param name="form">What to show.</param>
    void ShowUnlock(UnlockForm form);

    /// <summary>Hands over what was typed and clears the field.</summary>
    /// <returns>The caller disposes it.</returns>
    SecretText TakePassword();

    /// <summary>Clears the field for the password, a paste that still waits included.</summary>
    void ClearPassword();

    /// <summary>
    /// Asks a question over the tab. <see cref="CloseQuestion"/> takes it away without an answer.
    /// </summary>
    /// <param name="form">The question.</param>
    /// <param name="answered">Called once with true when the user accepts.</param>
    void Ask(QuestionForm form, Action<bool> answered);

    /// <summary>Takes a question away; without one nothing happens.</summary>
    void CloseQuestion();

    /// <summary>Shows the database in place of the form.</summary>
    /// <param name="notice">Why it cannot be changed, or null when it can.</param>
    void ShowDatabase(string? notice);

    /// <summary>Shows the tree.</summary>
    /// <param name="rows">The rows, new ones after each change.</param>
    /// <param name="selected">The row of the selected group.</param>
    void ShowGroups(IRows<GroupRow> rows, int selected);

    /// <summary>Shows the table.</summary>
    /// <param name="rows">The rows, new ones after each change.</param>
    /// <param name="selected">The row of the selected entry, or null.</param>
    /// <param name="order">The order, for the mark in the header of the column.</param>
    void ShowEntries(IRows<EntryRow> rows, int? selected, EntryOrder order);

    /// <summary>Shows the details of an entry.</summary>
    /// <param name="details">The details.</param>
    void ShowDetails(DetailsForm details);

    /// <summary>Shows the value of a field in place of the dots. At most one shows.</summary>
    /// <param name="place">The field.</param>
    /// <param name="value">The view disposes it, at the latest with <see cref="HideValue"/>.</param>
    void ShowValue(FieldPlace place, SecretText value);

    /// <summary>Hides the value again and clears it; without one nothing happens.</summary>
    void HideValue();

    /// <summary>Shows what came of a search under its field.</summary>
    /// <param name="text">The line, or null for none.</param>
    void ShowSearchResult(string? text);

    /// <summary>Gives the focus to the field for the search.</summary>
    void FocusSearch();

    /// <summary>Empties the field for the search and the line under it.</summary>
    void ClearSearch();

    /// <summary>Empties the tree.</summary>
    void ClearGroups();

    /// <summary>Empties the table.</summary>
    void ClearEntries();

    /// <summary>Empties the details and clears a value that shows.</summary>
    void ClearDetails();
}
