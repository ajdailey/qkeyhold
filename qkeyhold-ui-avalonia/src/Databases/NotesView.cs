using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// A text of any length that wraps. A long one is split at line ends and spaces, and only the parts near the
/// screen are laid out: the toolkit needs some tenths of a second for the longest notes. All of the text is in
/// a part: one that has too many pieces when its fonts are known gives its rest to a further part.
/// </summary>
internal sealed class NotesView : Panel
{
    /// <summary>The length from which a text is split, and of its parts.</summary>
    private const int _longestPart = 2000;

    /// <summary>How far outside the screen the parts are ready.</summary>
    private const double _near = 300;

    /// <summary>The most pieces of other fonts and scripts in a part.</summary>
    private const int _mostPieces = 100;

    private readonly string? _look;
    private readonly List<Part> _parts = [];
    private string _text;
    private double _width;
    private Rect _view = new(0, 0, 0, 1);
    private bool _isFollowing;

    /// <summary>Shows a text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="look">The class of its parts, or null.</param>
    internal NotesView(string text, string? look = null)
    {
        (_text, _look) = (text, look);
        foreach (var (start, length) in Split(text))
        {
            Insert(_parts.Count, start, length);
        }
    }

    /// <summary>Splits a text into parts that start on a line of their own.</summary>
    /// <returns>
    /// Where each part starts, and its length. Only a line end or a space is between two parts, or nothing.
    /// </returns>
    internal static IEnumerable<(int Start, int Length)> Split(string text)
    {
        var start = 0;
        while (Next(text.AsSpan(start)) is var most && most < text.Length - start)
        {
            var (length, skipped) = FindEnd(text.AsSpan(start), most);
            yield return (start, length);
            start += length + skipped;
        }
        yield return (start, text.Length - start);

        static int Next(ReadOnlySpan<char> rest) =>
            FittedText.LengthOf(rest[..Math.Min(rest.Length, _longestPart)], _mostPieces);
    }

    /// <summary>Drops the text.</summary>
    internal void Clear()
    {
        _text = "";
        foreach (var part in _parts)
        {
            (part.Start, part.Length, part.Block.Text) = (0, 0, null);
        }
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
            foreach (var part in _parts)
            {
                part.Height =
                    _width > 0 && part.Height > 0
                        ? part.Height * _width / width
                        : Guess(part, width);
            }
            _width = width;
        }
        var top = 0.0;
        // Fit can add a part behind the one it is asked for.
        for (var i = 0; i < _parts.Count; i++)
        {
            var part = _parts[i];
            var isNear =
                _parts.Count == 1
                || (top < _view.Bottom + _near && top + part.Height > _view.Top - _near);
            // Without time a part stays as it was, or hidden, until the next turn.
            var isReady = isNear && Fit(i, width);
            part.Block.IsVisible = isReady || (isNear && part.IsFitted && part.Width > 0);
            if (isReady)
            {
                part.Block.Measure(new Size(width, double.PositiveInfinity));
                (part.Height, part.Width) = (part.Block.DesiredSize.Height, width);
            }
            top += part.Height;
        }
        return new Size(_parts.Count == 1 ? _parts[0].Block.DesiredSize.Width : width, top);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        foreach (var part in _parts)
        {
            part.Block.Arrange(new Rect(0, top, finalSize.Width, part.Height));
            top += part.Height;
        }
        return finalSize;
    }

    /// <summary>Where a part that can have a number of characters ends.</summary>
    /// <param name="rest">The text from the start of the part.</param>
    /// <param name="most">The most characters, fewer than there are.</param>
    /// <returns>Its length, and what is left out behind it because the next part starts a line.</returns>
    private static (int Length, int Skipped) FindEnd(ReadOnlySpan<char> rest, int most)
    {
        var end = rest[..most].LastIndexOf('\n');
        if (end < 0)
        {
            end = rest[..most].LastIndexOf(' ');
            // A space at the start would leave an empty line.
            end = end == 0 ? -1 : end;
        }
        if (end >= 0)
        {
            return (end, 1);
        }
        // Between two characters, not between a letter and its marks.
        var length = 0;
        while (
            StringInfo.GetNextTextElementLength(rest[length..]) is var next && length + next <= most
        )
        {
            length += next;
        }
        return (length > 0 ? length : Math.Max(1, FittedText.WholeCharacters(rest, most)), 0);
    }

    private Part Insert(int index, int start, int length)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap };
        if (_look is not null)
        {
            block.Classes.Add(_look);
        }
        var part = new Part(block) { Start = start, Length = length };
        _parts.Insert(index, part);
        Children.Insert(index, block);
        if (_parts.Count > 1 && !_isFollowing)
        {
            _isFollowing = true;
            EffectiveViewportChanged += (_, e) => Follow(e.EffectiveViewport);
        }
        return part;
    }

    /// <summary>A height from the number of lines and characters.</summary>
    private double Guess(Part part, double width)
    {
        var perLine = Math.Max(1, width / (part.Block.FontSize / 2));
        var lines = _text.AsSpan(part.Start, part.Length).Count('\n') + 1;
        return (lines + (part.Length / perLine)) * part.Block.FontSize * 1.4;
    }

    /// <summary>Gives a part its text, when this turn has time for it.</summary>
    private bool Fit(int index, double width)
    {
        var part = _parts[index];
        if (part.Block.IsMeasureValid && part.IsFitted && part.Width == width)
        {
            return true;
        }
        if (!TextTurn.HasTime(this))
        {
            return false;
        }
        if (!part.IsFitted)
        {
            var (text, end) = Make(part);
            if (text is not null && end < part.Length)
            {
                var (length, skipped) = FindEnd(_text.AsSpan(part.Start, part.Length), end);
                var start = part.Start + length + skipped;
                var next = Insert(index + 1, start, part.Length - length - skipped);
                next.Height = Guess(next, width);
                part.Length = length;
                // Its fonts are known now, and it has no more pieces than before.
                (text, _) = Make(part);
            }
            part.Block.Text = text is null
                ? null
                : CutDirection.Keep(_text, part.Start, part.Length, text);
            part.IsFitted = text is not null;
        }
        return part.IsFitted;
    }

    private (string? Text, int End) Make(Part part) =>
        FittedText.MakePart(
            _text.Substring(part.Start, part.Length),
            _longestPart,
            2 * _mostPieces,
            part.Block,
            this
        );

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
        protected override string? GetNameCore() => owner._text;

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Text;

        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    }

    /// <summary>A part of the text, and the block that shows it.</summary>
    private sealed class Part(TextBlock block)
    {
        internal TextBlock Block { get; } = block;

        internal int Start { get; set; }

        internal int Length { get; set; }

        /// <summary>Whether the block has the text.</summary>
        internal bool IsFitted { get; set; }

        /// <summary>The width it was laid out in.</summary>
        internal double Width { get; set; }

        /// <summary>The height in that width, or a guess.</summary>
        internal double Height { get; set; }
    }
}
