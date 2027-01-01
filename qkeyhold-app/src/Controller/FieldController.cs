using QKeyhold.App.Browse;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Controller;

/// <summary>
/// Copies fields of the selected entry and shows the hidden ones, at most one and for a short time. Each
/// value is read for that one action. Runs on the UI thread.
/// </summary>
internal sealed class FieldController
{
    /// <summary>The longest time a value shows.</summary>
    internal static readonly TimeSpan ShowTime = TimeSpan.FromSeconds(30);

    /// <summary>The most characters that show. Each one is measured on the UI thread.</summary>
    internal const int LongestShown = 4096;

    /// <summary>The most characters that are copied; the system takes them in one piece.</summary>
    internal const int LongestCopied = 1_000_000;

    private readonly IDatabaseView _view;
    private readonly DatabaseTools _tools;
    private readonly BrowseController _browse;
    private readonly Lane _copying;
    private readonly Lane _showing;
    private readonly UiTimer _end;

    /// <summary>The field that shows or is being read to show, or null.</summary>
    private FieldPlace? _shown;

    /// <summary>Connects the controller to its tab.</summary>
    /// <param name="view">The tab.</param>
    /// <param name="tools">Shared by all tabs.</param>
    /// <param name="browse">Knows the selected entry.</param>
    internal FieldController(IDatabaseView view, DatabaseTools tools, BrowseController browse)
    {
        (_view, _tools, _browse) = (view, tools, browse);
        (_copying, _showing) = (tools.Lane(), tools.Lane());
        _end = tools.Timer("hide-value");
        view.CopyRequested += Copy;
        view.CellCopyRequested += CopyCell;
        view.ShowRequested += Toggle;
    }

    /// <summary>Copies a field of the selected entry.</summary>
    /// <param name="place">The field.</param>
    internal void Copy(FieldPlace place)
    {
        if (_browse.Entry is { } entry)
        {
            Copy(entry, place);
        }
    }

    /// <summary>Shows a field of the selected entry, or hides it when it shows.</summary>
    /// <param name="place">The field.</param>
    internal void Toggle(FieldPlace place)
    {
        var isShown = _shown == place;
        Hide();
        // A place for the value is there with the details only.
        if (isShown || _browse is not { HasDetails: true, Entry: { } entry, List: { } list })
        {
            return;
        }
        _shown = place;
        _showing.Start<SecretText>(
            "show-field",
            cancel => Task.FromResult(EntryFields.Read(list, entry, place, cancel)),
            value => Show(place, value),
            () =>
            {
                _shown = null;
                _tools.Clipboard.TellFailure(Messages.Get(UiText.OverlayNotRead));
            }
        );
    }

    /// <summary>Hides the value that shows and ends the reading of one.</summary>
    internal void Hide()
    {
        _end.Stop();
        _showing.End();
        if (_shown is not null)
        {
            _shown = null;
            _view.HideValue();
        }
    }

    /// <summary>Ends all work and hides the value.</summary>
    internal void End()
    {
        _copying.End();
        Hide();
    }

    private void Show(FieldPlace place, SecretText value)
    {
        if (value.Span.Length is 0 or > LongestShown)
        {
            var isEmpty = value.Span.IsEmpty;
            value.Dispose();
            _shown = null;
            _tools.Clipboard.TellFailure(
                Messages.Get(isEmpty ? Missing(place.Kind) : UiText.OverlayTooLongToShow)
            );
            return;
        }
        _view.ShowValue(place, value);
        _end.Start(ShowTime, Hide);
    }

    private void CopyCell(int row, EntryColumn column)
    {
        if (_browse.EntryAt(row) is not { } entry)
        {
            return;
        }
        switch (column)
        {
            case EntryColumn.UserName:
                Copy(entry, new FieldPlace(FieldKind.UserName));
                break;
            case EntryColumn.Address:
                Copy(entry, new FieldPlace(FieldKind.Address));
                break;
#pragma warning disable CA2000 // The clipboard disposes it.
            case EntryColumn.Changed when _browse.DayOf(entry) is { Length: > 0 } day:
                _tools.Clipboard.Copy(new SecretText(day), UiText.CopiedDate);
#pragma warning restore CA2000
                break;
        }
    }

    private void Copy(EntryItem entry, FieldPlace place)
    {
        var list = _browse.List!;
        _copying.Start<SecretText>(
            "copy-field",
            cancel => Task.FromResult(EntryFields.Read(list, entry, place, cancel)),
            value =>
            {
                if (value.Span.Length is 0 or > LongestCopied)
                {
                    var isEmpty = value.Span.IsEmpty;
                    value.Dispose();
                    _tools.Clipboard.TellFailure(
                        Messages.Get(isEmpty ? Missing(place.Kind) : UiText.OverlayTooLongToCopy)
                    );
                    return;
                }
                _tools.Clipboard.Copy(value, Copied(place.Kind));
            },
            () => _tools.Clipboard.TellFailure(Messages.Get(UiText.OverlayNotCopied))
        );
    }

    private static UiText Copied(FieldKind kind) =>
        kind switch
        {
            FieldKind.Password => UiText.CopiedPassword,
            FieldKind.UserName => UiText.CopiedUserName,
            FieldKind.Address => UiText.CopiedAddress,
            FieldKind.Notes => UiText.CopiedNotes,
            _ => UiText.CopiedField,
        };

    private static UiText Missing(FieldKind kind) =>
        kind switch
        {
            FieldKind.Password => UiText.OverlayNoPassword,
            FieldKind.UserName => UiText.OverlayNoUserName,
            FieldKind.Address => UiText.OverlayNoAddress,
            _ => UiText.OverlayEmptyField,
        };
}
