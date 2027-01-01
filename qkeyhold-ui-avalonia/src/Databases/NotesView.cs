using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// A text of any length that wraps. A long one is split at line ends and spaces, and only the parts near the
/// screen are laid out: the toolkit needs some tenths of a second for the longest notes.
/// </summary>
internal sealed class NotesView : Panel
{
    /// <summary>The length from which a text is split, and of its parts.</summary>
    private const int _part = 2000;

    /// <summary>How far outside the screen the parts are ready.</summary>
    private const double _near = 300;

    private readonly double[] _heights;
    private double _width;
    private Rect _view = new(0, 0, 0, 1);

    /// <summary>Shows a text.</summary>
    /// <param name="text">The text.</param>
    internal NotesView(string text)
    {
        foreach (var part in Split(text))
        {
            Children.Add(new TextBlock { Text = part, TextWrapping = TextWrapping.Wrap });
        }
        _heights = new double[Children.Count];
        if (Children.Count > 1)
        {
            EffectiveViewportChanged += (_, e) => Follow(e.EffectiveViewport);
        }
    }

    /// <summary>Splits a text into parts that start on a line of their own.</summary>
    internal static IEnumerable<string> Split(string text)
    {
        var start = 0;
        while (text.Length - start > _part)
        {
            var piece = text.AsSpan(start, _part);
            var end = piece.LastIndexOf('\n');
            if (end < 0)
            {
                end = piece.LastIndexOf(' ');
            }
            // The line end or space goes, because the next part starts a line. Without one the cut is between
            // two characters, not in the middle of one.
            var (length, skipped) =
                end >= 0 ? (end, 1) : (_part - (char.IsHighSurrogate(piece[^1]) ? 1 : 0), 0);
            yield return text.Substring(start, length);
            start += length + skipped;
        }
        yield return text[start..];
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = Math.Max(1, availableSize.Width);
        if (width != _width)
        {
            // Until a part is laid out, its height follows from the width.
            for (var i = 0; i < _heights.Length; i++)
            {
                _heights[i] =
                    _width > 0 && _heights[i] > 0
                        ? _heights[i] * _width / width
                        : Guess((TextBlock)Children[i], width);
            }
            _width = width;
        }
        var top = 0.0;
        for (var i = 0; i < _heights.Length; i++)
        {
            var isNear =
                _heights.Length == 1
                || (top < _view.Bottom + _near && top + _heights[i] > _view.Top - _near);
            Children[i].IsVisible = isNear;
            if (isNear)
            {
                Children[i].Measure(new Size(width, double.PositiveInfinity));
                _heights[i] = Children[i].DesiredSize.Height;
            }
            top += _heights[i];
        }
        return new Size(_heights.Length == 1 ? Children[0].DesiredSize.Width : width, top);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        for (var i = 0; i < _heights.Length; i++)
        {
            Children[i].Arrange(new Rect(0, top, finalSize.Width, _heights[i]));
            top += _heights[i];
        }
        return finalSize;
    }

    /// <summary>A height from the number of lines and characters.</summary>
    private static double Guess(TextBlock part, double width)
    {
        var text = part.Text ?? "";
        var perLine = Math.Max(1, width / (part.FontSize / 2));
        return (text.Count(each => each == '\n') + 1 + (text.Length / perLine))
            * part.FontSize
            * 1.4;
    }

    private void Follow(Rect view)
    {
        if (view != _view && view.Height > 0)
        {
            _view = view;
            InvalidateMeasure();
        }
    }

    /// <summary>One text for a screen reader, with the parts that are not laid out.</summary>
    private sealed class Peer(NotesView owner) : ControlAutomationPeer(owner)
    {
        protected override string? GetNameCore() =>
            string.Join('\n', owner.Children.OfType<TextBlock>().Select(part => part.Text));

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Text;

        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    }
}
