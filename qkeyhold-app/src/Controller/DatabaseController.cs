using Microsoft.Extensions.Logging;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.IO;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.App.Controller;

/// <summary>What the controllers of all tabs share.</summary>
/// <param name="Desk">Views, store and engine.</param>
/// <param name="Os">Opens key files.</param>
/// <param name="Work">Runs work the user waits for.</param>
/// <param name="Upkeep">Ends sessions.</param>
/// <param name="Clipboard">Takes copied values.</param>
/// <param name="Timer">Makes a timer with a name.</param>
/// <param name="Log">Receives failures.</param>
internal sealed record DatabaseTools(
    DatabaseDesk Desk,
    OsTraits Os,
    BusyWork Work,
    Upkeep Upkeep,
    ClipboardController Clipboard,
    Func<string, UiTimer> Timer,
    ILogger Log
)
{
    /// <summary>Makes a lane for one kind of work.</summary>
    internal Lane Lane() => new(Work, Upkeep, Log);
}

/// <summary>
/// One tab: unlocks its database, shows it and locks it. It holds a password only between the form and the
/// key. Runs on the UI thread.
/// </summary>
internal sealed class DatabaseController
{
    /// <summary>The most characters of a file or folder name that show.</summary>
    internal const int NameLength = 200;

    private const string _extension = ".kdbx";

    private readonly DatabaseTools _tools;
    private readonly DatabaseReference _database;
    private readonly BrowseController _browse;
    private readonly FieldController _fields;
    private readonly Lane _unlocking;
    private readonly Action _changed;
    private DatabaseSession? _session;

    /// <summary>The path of the chosen key file. It stays until the tab closes and goes nowhere else.</summary>
    private string? _keyFile;
    private string? _failure;

    /// <summary>What the key derivation may cost: the default, or what the user accepted.</summary>
    private KeyDerivationLimits _limits = KeyDerivationLimits.Default;
    private bool _isClosed;

    /// <summary>Connects the controller to its tab and shows the form.</summary>
    /// <param name="view">The tab.</param>
    /// <param name="database">The database.</param>
    /// <param name="tools">Shared by all tabs.</param>
    /// <param name="changed">Called when <see cref="State"/> has changed.</param>
    internal DatabaseController(
        IDatabaseView view,
        DatabaseReference database,
        DatabaseTools tools,
        Action changed
    )
    {
        (View, _database, _tools, _changed) = (view, database, tools, changed);
        Name = Clean(database.Name);
        _unlocking = tools.Lane();
        _browse = new BrowseController(view, tools.Desk.Clock, tools.Lane, FollowEntry);
        _fields = new FieldController(view, tools, _browse);
        view.UnlockRequested += Unlock;
        view.UnlockCanceled += Cancel;
        view.KeyFileRequested += ChooseKeyFile;
        view.KeyFileRemoved += () => SetKeyFile(null);
        ShowForm();
    }

    /// <summary>The tab.</summary>
    internal IDatabaseView View { get; }

    /// <summary>The file name, clean.</summary>
    internal string Name { get; }

    /// <summary>What the tab shows.</summary>
    internal TabState State { get; private set; }

    /// <summary>Whether the database was open once.</summary>
    internal bool WasOpen { get; private set; }

    /// <summary>Whether an entry is selected.</summary>
    internal bool HasEntry => _browse.Entry is not null;

    /// <summary>Copies a field of the selected entry.</summary>
    internal void Copy(FieldKind kind) => _fields.Copy(new FieldPlace(kind));

    /// <summary>Shows the password of the selected entry, or hides it.</summary>
    internal void TogglePassword() => _fields.Toggle(new FieldPlace(FieldKind.Password));

    /// <summary>Hides a value that shows, because the user leaves the tab or the window.</summary>
    internal void HideValue() => _fields.Hide();

    /// <summary>
    /// Locks the database, or ends an unlock that runs. When it returns, the view holds nothing of the
    /// database, and the session clears its memory on a worker.
    /// </summary>
    /// <returns>Whether there was something to lock.</returns>
    internal bool Lock()
    {
        if (State == TabState.Locked)
        {
            // What was typed is as private as what is open.
            Try("Clearing the password", View.ClearPassword);
            Try("Closing a question", View.CloseQuestion);
            return false;
        }
        End();
        State = TabState.Locked;
        // The other tabs are locked after this one, whatever happens here.
        Try("Showing the form", ShowForm);
        Try("Showing the state", _changed);
        return true;
    }

    /// <summary>Does the same before the tab is removed, and shows nothing any more.</summary>
    internal void Close()
    {
        if (!_isClosed)
        {
            _isClosed = true;
            End();
            _keyFile = null;
        }
    }

    /// <summary>
    /// Everything that holds content, in the order of a lock. Each step runs although the one before failed.
    /// </summary>
    private void End()
    {
        _unlocking.End();
        Try("Hiding a value", _fields.End);
        Try("Ending the view of a database", _browse.End);
        Try("Clearing the details", View.ClearDetails);
        Try("Clearing the entries", View.ClearEntries);
        Try("Clearing the groups", View.ClearGroups);
        Try("Clearing the search", View.ClearSearch);
        Try("Clearing the password", View.ClearPassword);
        Try("Closing a question", View.CloseQuestion);
        if (_session is { } session)
        {
            _session = null;
            _tools.Upkeep.End(session, _tools.Desk.Places.AddressText(_database));
        }
        (_failure, _limits) = (null, KeyDerivationLimits.Default);
    }

    /// <summary>A value belongs to the entry before.</summary>
    private void FollowEntry()
    {
        _fields.Hide();
        _changed();
    }

    private void Try(string what, Action step)
    {
        try
        {
            step();
        }
        catch (Exception e)
        {
            Upkeep.Log(_tools.Log, what, e);
        }
    }

    private void Unlock()
    {
        if (_isClosed || State != TabState.Locked)
        {
            return;
        }
#pragma warning disable CA2000 // The request disposes itself at its end, and Start does without one.
        if (CreateRequest() is { } request)
#pragma warning restore CA2000
        {
            Start(request);
        }
        else
        {
            Fail(new SessionResult.NoKeyFile(), hadPassword: false);
        }
    }

    /// <summary>Takes what was typed.</summary>
    /// <returns>The receiver disposes it. Null when no key file can have the chosen path.</returns>
    private UnlockRequest? CreateRequest()
    {
        var password = View.TakePassword();
        SteadyFile? keyFile;
        try
        {
            keyFile = OpenKeyFile();
        }
        catch (Exception e) when (e is IOException or ArgumentException)
        {
            // The form says so.
            password.Dispose();
            return null;
        }
        return new UnlockRequest(
            _tools.Desk,
            _tools.Upkeep,
            _database,
            password,
            keyFile,
            _limits,
            BrowseController.FirstOrder
        );
    }

    private void Start(UnlockRequest request)
    {
        var isStarted = false;
        try
        {
            // First the state: a quick result must not be overtaken by it.
            (State, _failure) = (TabState.Unlocking, null);
            ShowForm();
            _changed();
            isStarted = _unlocking.Start<UnlockOutcome>(
                "unlock-database",
                request.RunAsync,
                outcome => Finish(outcome, request.HasPassword),
                () => Fail(null, request.HasPassword)
            );
        }
        finally
        {
            if (!isStarted)
            {
                request.Dispose();
            }
        }
    }

    private SteadyFile? OpenKeyFile() =>
        _keyFile is { } path
            ? new SteadyFile(
                ConfiguredPath.Resolve(
                    path,
                    Path.GetPathRoot(path) ?? "",
                    PathKind.Unseen,
                    _tools.Os
                ),
                DatabaseSession.LongestKeyFile,
                _tools.Os
            )
            : null;

    private void Cancel()
    {
        if (State != TabState.Unlocking)
        {
            return;
        }
        _unlocking.End();
        State = TabState.Locked;
        ShowForm();
        _changed();
    }

    private void Finish(UnlockOutcome outcome, bool hadPassword)
    {
        switch (outcome.Result)
        {
            case SessionResult.Opened(var session):
                _session = session;
                (State, WasOpen) = (TabState.Open, true);
                View.ShowDatabase(UnlockTexts.ReadOnly(session.Database.ReadOnlyReasons));
                _browse.Show(outcome, Name);
                ShowHeader();
                _changed();
                break;
            case SessionResult.NotOpened(OpenResult.OverLimit(var cost, _)):
                State = TabState.Locked;
                ShowForm();
                _changed();
                View.Ask(UnlockTexts.Cost(cost), accepted => AcceptCost(cost, accepted));
                break;
            default:
                Fail(outcome.Result, hadPassword);
                break;
        }
    }

    /// <summary>The password is gone by now, so the user enters it again.</summary>
    private void AcceptCost(KeyDerivationCost cost, bool accepted)
    {
        if (!accepted || _isClosed || State != TabState.Locked)
        {
            return;
        }
        _limits = Raise(cost);
        _failure = Messages.Get(UiText.CostAccepted);
        ShowForm();
    }

    /// <summary>The default limits, raised to what the user has seen and nothing more.</summary>
    private static KeyDerivationLimits Raise(KeyDerivationCost cost)
    {
        var normal = KeyDerivationLimits.Default;
        if (cost.Function == KeyDerivationFunction.AesKdf)
        {
            return normal with { Rounds = Math.Max(normal.Rounds, cost.Passes) };
        }
        var work = Math.BigMul(cost.Memory, cost.Passes, out var low) == 0 ? low : ulong.MaxValue;
        return normal with
        {
            Memory = Math.Max(normal.Memory, cost.Memory),
            Work = Math.Max(normal.Work, work),
            Lanes = Math.Max(normal.Lanes, cost.Lanes),
        };
    }

    /// <summary>The key file stays, and the field is empty since its text was taken.</summary>
    private void Fail(SessionResult? result, bool hadPassword)
    {
        State = TabState.Locked;
        _failure = result is null
            ? Messages.Get(UiText.OpenFailed)
            : UnlockTexts.Failure(result, hadPassword, _keyFile is not null);
        ShowForm();
        _changed();
    }

    private void ChooseKeyFile()
    {
        if (State == TabState.Locked)
        {
            _tools.Desk.View.ChooseFile(FileChoice.KeyFile, SetKeyFile);
        }
    }

    private void SetKeyFile(string? path)
    {
        // A file dialog can answer after a lock or a close.
        if (_isClosed || State != TabState.Locked)
        {
            return;
        }
        _keyFile = path;
        ShowForm();
    }

    private void ShowForm()
    {
        ShowHeader();
        View.ShowUnlock(
            new UnlockForm(
                Messages.Format(WasOpen ? UiText.LockedTitle : UiText.UnlockTitle, Name),
                Folder(),
                _keyFile is { } path ? Clean(Path.GetFileName(path)) : null,
                _failure,
                State == TabState.Unlocking
            )
        );
    }

    private void ShowHeader() =>
        View.SetHeader(
            new TabHeader(
                Name.EndsWith(_extension, StringComparison.OrdinalIgnoreCase)
                && Name.Length > _extension.Length
                    ? Name[..^_extension.Length].TrimEnd()
                    : Name,
                Folder(),
                State,
                WasOpen
            )
        );

    private string Folder() => Clean(_tools.Desk.Places.FolderNameOf(_database));

    /// <summary>Cleans a file or folder name.</summary>
    internal static string Clean(string name) => HostText.Clean(name, new(NameLength));
}
