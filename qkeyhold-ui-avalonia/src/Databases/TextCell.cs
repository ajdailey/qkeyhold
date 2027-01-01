using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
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

    private readonly TextBlock _text = new() { TextTrimming = TextTrimming.CharacterEllipsis };

    /// <summary>Has a text only while the tooltip is open.</summary>
    private readonly TextBlock _tip = new() { TextWrapping = TextWrapping.Wrap };
    private IconView? _sign;
    private Border? _badge;
    private string? _marked;
    private bool _isHidden;

    /// <summary>Creates an empty cell.</summary>
    internal TextCell()
    {
        // So the pointer finds the whole cell, not only the line of text in it.
        Background = Brushes.Transparent;
        Children.Add(_text);
        ToolTip.SetTip(this, _tip);
        ToolTip.AddToolTipOpeningHandler(this, (_, e) =>
        {
            _tip.Text = TipText();
            e.Cancel = _tip.Text is null;
        });
        ToolTip.AddToolTipClosingHandler(this, (_, _) => _tip.Text = null);
    }

    /// <summary>What a screen reader says, made when it asks.</summary>
    internal string Spoken
    {
        get
        {
            var text = _isHidden ? Messages.Get(UiText.HiddenValue) : _text.Text ?? "";
            return _marked is null ? text : $"{text}. {MarkText()}";
        }
    }

    /// <summary>The line of the text.</summary>
    internal TextBlock Line => _text;

    /// <summary>Shows a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="isExpired">Whether to add the word for it.</param>
    internal void Show(ShownText text, bool isExpired = false)
    {
        CloseTip();
        _text.Text = text.Text;
        (_marked, _isHidden) = (text.Marked, text.IsHidden);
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
        (_text.Text, _marked, _isHidden) = (null, null, false);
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
        _text.Measure(new Size(rest, availableSize.Height));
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

    private IEnumerable<Control> Extras() => Children.Skip(1).Where(child => child.IsVisible);

    private string? TipText() =>
        MarkText()
        ?? (_text.TextLayout.TextLines.Any(line => line.HasCollapsed) ? _text.Text : null);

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
