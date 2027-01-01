using System.Text.RegularExpressions;
using QKeyhold.App.Browse;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;

namespace QKeyhold.App.Controller;

/// <summary>Searches the entries of one tab on a worker. Runs on the UI thread.</summary>
internal sealed class SearchController
{
    private readonly IDatabaseView _view;
    private readonly Lane _searching;
    private readonly Action _found;
    private SearchForm? _form;

    /// <summary>Creates it for a tab.</summary>
    /// <param name="view">The tab.</param>
    /// <param name="lane">For the searches.</param>
    /// <param name="found">Called when <see cref="Hits"/> has changed.</param>
    internal SearchController(IDatabaseView view, Lane lane, Action found) =>
        (_view, _searching, _found) = (view, lane, found);

    /// <summary>For each entry whether it was found, or null without a search.</summary>
    internal bool[]? Hits { get; private set; }

    /// <summary>Searches, or ends the search for a blank text. The last result stays until the next is there.</summary>
    /// <param name="list">The list.</param>
    /// <param name="group">The selected group.</param>
    /// <param name="form">What to find.</param>
    internal void Run(DatabaseList list, GroupItem group, SearchForm form)
    {
        if (string.IsNullOrWhiteSpace(form.Text))
        {
            var hadHits = Hits is not null;
            End();
            _view.ShowSearchResult(null);
            if (hadHits)
            {
                _found();
            }
            return;
        }
        _form = form;
        var searched = form.InGroup ? group : list.Groups[0];
        _searching.Start(
            "search-entries",
            cancel => Task.FromResult(EntrySearch.Run(list, searched, form, cancel)),
            result =>
            {
                Hits = result.Hits;
                _view.ShowSearchResult(Describe(result));
                _found();
            },
            () => _view.ShowSearchResult(Messages.Get(UiText.SearchFailed))
        );
    }

    /// <summary>Follows another group: it is searched, or ends a search in all groups.</summary>
    /// <param name="list">The list.</param>
    /// <param name="group">The group.</param>
    /// <returns>Whether the table waits for the new result.</returns>
    internal bool Follow(DatabaseList list, GroupItem group)
    {
        if (_form is { InGroup: true } form)
        {
            Run(list, group, form);
            return true;
        }
        if (_form is not null)
        {
            End();
            _view.ClearSearch();
        }
        return false;
    }

    /// <summary>Ends the search and forgets what was typed.</summary>
    internal void End()
    {
        _searching.End();
        (_form, Hits) = (null, null);
    }

    private static string Describe(SearchResult result)
    {
        if (result.Defect is { } defect)
        {
            return Messages.Format(UiText.SearchBadPattern, Explain(defect.Error), defect.Place);
        }
        var found =
            result.Count == 1
                ? Messages.Get(UiText.SearchOneFound)
                : Messages.Format(UiText.SearchFound, result.Count);
        return result.IsCut ? Messages.Format(UiText.SearchTooSlow, found) : found;
    }

    /// <summary>The words of .NET are English and quote the pattern.</summary>
    private static string Explain(RegexParseError error) =>
        Messages.Get(
            error switch
            {
                RegexParseError.InsufficientClosingParentheses => UiText.PatternNotClosed,
                RegexParseError.InsufficientOpeningParentheses => UiText.PatternNotOpened,
                RegexParseError.UnterminatedBracket => UiText.PatternBracket,
                RegexParseError.QuantifierAfterNothing
                or RegexParseError.NestedQuantifiersNotParenthesized => UiText.PatternRepeat,
                RegexParseError.ReversedCharacterRange
                or RegexParseError.ReversedQuantifierRange
                or RegexParseError.ShorthandClassInCharacterRange => UiText.PatternRange,
                RegexParseError.UnescapedEndingBackslash
                or RegexParseError.UnrecognizedEscape
                or RegexParseError.InsufficientOrInvalidHexDigits
                or RegexParseError.MissingControlCharacter
                or RegexParseError.UnrecognizedControlCharacter
                or RegexParseError.InvalidUnicodePropertyEscape
                or RegexParseError.MalformedUnicodePropertyEscape
                or RegexParseError.MalformedNamedReference
                or RegexParseError.UndefinedNamedReference
                or RegexParseError.UndefinedNumberedReference => UiText.PatternEscape,
                _ => UiText.PatternOther,
            }
        );
}
