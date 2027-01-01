using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// One line with a text of a database, a sign when it has characters nobody can see, and the word for what
/// has expired. The tooltip has the whole text when the line is too short for it.
/// </summary>
internal sealed class TextCell : Panel
{
    private const double _gap = 6;

    /// <summary>No character that shows is narrower on average, as a part of the size of the text.</summary>
    private const double _narrowest = 0.2;

    /// <summary>The most pieces of other fonts and scripts that one line lays out.</summary>
    private const int _mostPieces = 32;

    /// <summary>The same for the tooltip, and its most characters.</summary>
    private const int _mostTipPieces = 100;
    private const int _longestTip = 1000;

    private readonly TextBlock _text = new() { TextTrimming = TextTrimming.CharacterEllipsis };

    /// <summary>Has a text only while the tooltip is open.</summary>
    private readonly TextBlock _tip = new() { TextWrapping = TextWrapping.Wrap };
    private IconView? _sign;
    private Border? _badge;
    private string? _full;
    private string? _marked;
    private bool _isHidden;
    private bool _keepsEnd;

    /// <summary>What the line had room for when it was laid out.</summary>
    private Size _room;

    /// <summary>For which length and size <see cref="_text"/> has the start of the text; 0 for none yet.</summary>
    private (int Length, double Size) _fitted;

    /// <summary>Creates an empty cell.</summary>
    internal TextCell()
    {
        // So the pointer finds the whole cell, not only the line of text in it.
        Background = Brushes.Transparent;
        Children.Add(_text);
        ToolTip.SetTip(this, _tip);
        ToolTip.AddToolTipOpeningHandler(this, (_, e) =>
        {
            _tip.Text = TipText() is { } tip
                ? Make(tip, _longestTip, _mostTipPieces, _tip, owner: null)
                : null;
            e.Cancel = _tip.Text is null;
        });
        ToolTip.AddToolTipClosingHandler(this, (_, _) => _tip.Text = null);
    }

    /// <summary>What a screen reader says, made when it asks.</summary>
    internal string Spoken
    {
        get
        {
            var text = _isHidden ? Messages.Get(UiText.HiddenValue) : _full ?? "";
            return _marked is null ? text : $"{text}. {MarkText()}";
        }
    }

    /// <summary>The line with as much of the text as it has room for.</summary>
    internal TextBlock Line => _text;

    /// <summary>Shows a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="isExpired">Whether to add the word for it.</param>
    internal void Show(ShownText text, bool isExpired = false)
    {
        CloseTip();
        (_text.Text, _full, _fitted, _room) = (null, text.Text, default, default);
        (_marked, _isHidden, _keepsEnd) = (text.Marked, text.IsHidden, text.KeepsEnd);
        _text.TextTrimming = _keepsEnd
            ? TextTrimming.LeadingCharacterEllipsis
            : TextTrimming.CharacterEllipsis;
        InvalidateMeasure();
        if (_marked is not null && _sign is null)
        {
            _sign = new IconView(14, Signs.Hidden);
            Children.Add(_sign);
        }
        if (isExpired && _badge is null)
        {
            _badge = new Border
            {
                Child = new TextBlock { Text = Messages.Get(UiText.EntryExpired) },
            };
            _badge.Classes.Add("badge");
            Children.Add(_badge);
        }
        _sign?.IsVisible = _marked is not null;
        _badge?.IsVisible = isExpired;
    }

    /// <summary>Drops the text, also from an open tooltip.</summary>
    internal void Clear()
    {
        CloseTip();
        (_text.Text, _full, _fitted, _room) = (null, null, default, default);
        (_marked, _isHidden) = (null, false);
        _sign?.IsVisible = false;
        _badge?.IsVisible = false;
    }

    /// <summary>The line about characters nobody can see, or null.</summary>
    internal string? MarkText() =>
        _marked is null ? null : Messages.Format(UiText.HiddenCharacters, _marked);

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var (rest, height) = (availableSize.Width, 0.0);
        foreach (var extra in Extras())
        {
            extra.Measure(availableSize);
            rest = Math.Max(0, rest - extra.DesiredSize.Width - _gap);
            height = Math.Max(height, extra.DesiredSize.Height);
        }
        var room = new Size(rest, availableSize.Height);
        // In a turn without time the line stays as it was, which is empty at first.
        if (_full is null || (room == _room && _text.IsMeasureValid) || TextTurn.HasTime(this))
        {
            _room = Fit(rest) ? room : default;
            _text.Measure(room);
        }
        var width = _text.DesiredSize.Width + Extras().Sum(each => each.DesiredSize.Width + _gap);
        return new Size(width, Math.Max(height, _text.DesiredSize.Height));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var extras = Extras().Sum(each => each.DesiredSize.Width + _gap);
        var x = Math.Min(_text.DesiredSize.Width, Math.Max(0, finalSize.Width - extras));
        Place(_text, 0, x);
        foreach (var extra in Extras())
        {
            Place(extra, x + _gap, extra.DesiredSize.Width);
            x += extra.DesiredSize.Width + _gap;
        }
        return finalSize;

        void Place(Control control, double left, double width) =>
            control.Arrange(
                new Rect(
                    left,
                    Math.Max(0, (finalSize.Height - control.DesiredSize.Height) / 2),
                    width,
                    control.DesiredSize.Height
                )
            );
    }

    /// <summary>Gives the line the start of the text that can fill it, or the end.</summary>
    /// <returns>False when the search for a font has to wait.</returns>
    private bool Fit(double width)
    {
        if (_full is not { Length: > 0 } text)
        {
            return true;
        }
        var wanted = (Length: text.Length, Size: _text.FontSize);
        if (double.IsFinite(width))
        {
            wanted.Length = Math.Min(text.Length, (int)(width / (wanted.Size * _narrowest)) + 1);
        }
        if (wanted != _fitted)
        {
            var fitted = Make(text, wanted.Length, _mostPieces, _text, this);
            _fitted = fitted is null ? default : wanted;
            _text.Text = fitted;
            return fitted is not null;
        }
        return true;
    }

    private string? Make(string text, int length, int pieces, TextBlock block, Layoutable? owner) =>
        _keepsEnd
            ? FittedText.MakeEnd(text, length, pieces, block, owner)
            : FittedText.Make(text, length, pieces, block, owner);

    private IEnumerable<Control> Extras() => Children.Skip(1).Where(child => child.IsVisible);

    private string? TipText() =>
        MarkText()
        ?? (
            _full?.Length > _fitted.Length
            || (
                _keepsEnd
                    ? _text.Text?.StartsWith(FittedText.More, StringComparison.Ordinal)
                    : _text.Text?.EndsWith(FittedText.More, StringComparison.Ordinal)
            ) == true
            || _text.TextLayout.TextLines.Any(line => line.HasCollapsed)
                ? _full
                : null
        );

    private void CloseTip()
    {
        if (ToolTip.GetIsOpen(this))
        {
            ToolTip.SetIsOpen(this, false);
        }
        _tip.Text = null;
    }

    /// <summary>A text for a screen reader, which would read out the dots of a hidden value.</summary>
    private sealed class Peer(TextCell owner) : ControlAutomationPeer(owner)
    {
        protected override string? GetNameCore() => owner.Spoken;

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Text;

        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    }
}
