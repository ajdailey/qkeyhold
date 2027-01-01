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
/// has expired. Without room for both, a small sign takes the place of the word, or nothing does. The tooltip
/// has what the line is too short for.
/// </summary>
internal sealed class TextCell : Panel
{
    private const double _gap = 6;

    /// <summary>No character that shows is narrower on average, as a part of the size of the text.</summary>
    private const double _narrowest = 0.2;

    /// <summary>What the word for an expired entry leaves for the text, as a part of its size: about ten letters.</summary>
    private const double _leastText = 5;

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
    private IconView? _shortBadge;
    private string? _full;
    private string? _marked;
    private bool _isHidden;
    private bool _isExpired;
    private bool _keepsEnd;

    /// <summary>The room when the line was laid out.</summary>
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
        _isExpired = isExpired;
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
            _shortBadge = new IconView(14, Signs.Expired);
            _shortBadge.Classes.Add("expired");
            Children.AddRange([_badge, _shortBadge]);
        }
        _sign?.IsVisible = _marked is not null;
        _badge?.IsVisible = isExpired;
        _shortBadge?.IsVisible = false;
    }

    /// <summary>Drops the text, also from an open tooltip.</summary>
    internal void Clear()
    {
        CloseTip();
        (_text.Text, _full, _fitted, _room) = (null, null, default, default);
        (_marked, _isHidden, _isExpired) = (null, false, false);
        _sign?.IsVisible = false;
        _badge?.IsVisible = false;
        _shortBadge?.IsVisible = false;
    }

    /// <summary>The line about characters nobody can see, or null.</summary>
    internal string? MarkText() =>
        _marked is null ? null : Messages.Format(UiText.HiddenCharacters, _marked);

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var isNew = availableSize != _room || !_text.IsMeasureValid;
        // In a turn without time the line stays as it was, which is empty at first.
        if (isNew && (_full is null || TextTurn.HasTime(this)))
        {
            ChooseBadge(availableSize);
            var rest = Math.Max(0, Rest(availableSize));
            _room = Fit(rest) ? availableSize : default;
            _text.Measure(new Size(rest, availableSize.Height));
        }
        var height = 0.0;
        foreach (var extra in Extras())
        {
            extra.Measure(availableSize);
            height = Math.Max(height, extra.DesiredSize.Height);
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

    /// <summary>Shows the word for what has expired, the sign for it, or none, so that the text keeps room.</summary>
    private void ChooseBadge(Size room)
    {
        if (!_isExpired)
        {
            return;
        }
        (_badge!.IsVisible, _shortBadge!.IsVisible) = (false, false);
        var widest = Math.Max(0, Rest(room));
        var least = _text.FontSize * _leastText;
        if (RestWith(_badge) >= least)
        {
            _badge.IsVisible = true;
            return;
        }
        Fit(widest);
        _text.Measure(new Size(widest, room.Height));
        // A short text needs less.
        least = Math.Min(least, _text.DesiredSize.Width);
        foreach (var badge in new Control[] { _badge, _shortBadge })
        {
            if (RestWith(badge) >= least)
            {
                badge.IsVisible = true;
                return;
            }
        }

        double RestWith(Control badge)
        {
            badge.IsVisible = true;
            var rest = Rest(room);
            badge.IsVisible = false;
            return rest;
        }
    }

    /// <summary>What the signs that show leave for the text. Negative when they alone have no room.</summary>
    private double Rest(Size room)
    {
        var rest = room.Width;
        foreach (var extra in Extras())
        {
            extra.Measure(room);
            rest -= extra.DesiredSize.Width + _gap;
        }
        return rest;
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

    private string? TipText()
    {
        var text = TextTip();
        if (!_isExpired || _badge!.IsVisible)
        {
            return text;
        }
        var word = Messages.Get(UiText.EntryExpired);
        return text is null ? word : $"{word}. {text}";
    }

    private string? TextTip() =>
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

    /// <summary>
    /// A text for a screen reader, which would read out the dots of a hidden value. It has the word for what has
    /// expired also where that has no room.
    /// </summary>
    private sealed class Peer(TextCell owner) : ControlAutomationPeer(owner)
    {
        protected override string? GetNameCore() =>
            owner._isExpired
                ? $"{owner.Spoken}, {Messages.Get(UiText.EntryExpired)}"
                : owner.Spoken;

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Text;

        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    }
}
