using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using QKeyhold.App.I18n;
using QKeyhold.Core.Security;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// Shows a stored secret in as many lines as it needs, each made when it comes near the screen. It owns the value, and clears it with
/// <see cref="Dispose"/> or when it leaves its window. A screen reader learns only that a value shows.
/// </summary>
internal sealed class ShownSecret : Panel, IDisposable
{
    /// <summary>How far outside the screen the lines are ready.</summary>
    private const double _near = 100;

    private readonly SecretText _value;
    private readonly SecretLayout _layout = new();
    private readonly SecretFonts _fonts = new(isRenewed: false);

    /// <summary>Where each line starts, and the end of the value. They tell the length of each line.</summary>
    private int[] _starts = [];
    private SecretPresenter?[] _lines = [];
    private double _lineHeight;
    private double _width = -1;
    private Rect _view = new(0, 0, 0, 1);
    private bool _isDisposed;

    /// <summary>Takes a value.</summary>
    /// <param name="value">The value; this control disposes it.</param>
    internal ShownSecret(SecretText value)
    {
        _value = value;
        EffectiveViewportChanged += (_, e) =>
        {
            if (e.EffectiveViewport != _view && e.EffectiveViewport.Height > 0)
            {
                _view = e.EffectiveViewport;
                InvalidateMeasure();
            }
        };
    }

    /// <summary>The number of lines.</summary>
    internal int Lines => _lines.Length;

    /// <summary>Clears the value and the places of its characters. Callable more than once.</summary>
    public void Dispose()
    {
        if (!_isDisposed)
        {
            _isDisposed = true;
            Clear();
            _value.Dispose();
        }
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Dispose();
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (
            change.Property == TextElement.FontSizeProperty
            || change.Property == TextElement.FontFamilyProperty
        )
        {
            _width = -1;
            InvalidateMeasure();
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!_isDisposed && availableSize.Width != _width)
        {
            _width = availableSize.Width;
            Split();
        }
        for (var i = 0; i < _lines.Length; i++)
        {
            var top = i * _lineHeight;
            if (
                _lines[i] is null
                && top < _view.Bottom + _near
                && top + _lineHeight > _view.Top - _near
                && TextTurn.HasTime(this)
            )
            {
                Add(i);
            }
            _lines[i]?.Measure(availableSize);
        }
        return new Size(0, _lines.Length * _lineHeight);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        for (var i = 0; i < _lines.Length; i++)
        {
            _lines[i]?.Arrange(new Rect(0, i * _lineHeight, finalSize.Width, _lineHeight));
        }
        return finalSize;
    }

    /// <summary>Finds the lines: each is a part of the value that fits into the width.</summary>
    private void Split()
    {
        Clear();
        var glyphs = new SecretGlyphs(
            new Typeface(TextElement.GetFontFamily(this)),
            TextElement.GetFontSize(this),
            fonts: _fonts
        );
        _lineHeight = glyphs.Height;
        _layout.Measure(_value.Span, glyphs, shown: true, default);
        _starts = GC.AllocateArray<int>(_layout.Count + 2, pinned: true);
        // The caret of the presenter keeps one unit of the width.
        var room = _width - 1;
        var (lines, start, left) = (1, 0, 0.0);
        for (var i = 0; i < _layout.Count; i++)
        {
            var (place, at) = _layout[i];
            var isAfterLineEnd = place > 0 && _value.Span[place - 1] is '\n';
            if (place > start && (isAfterLineEnd || _layout[i + 1].Left - left > room))
            {
                _starts[lines++] = place;
                (start, left) = (place, at);
            }
        }
        _starts[lines] = _value.Span.Length;
        _lines = new SecretPresenter[lines];
        _layout.Clear();
    }

    private void Add(int index)
    {
        var line = new SecretPresenter(_fonts);
        _lines[index] = line;
        Children.Add(line);
        line.Show(
            () => _isDisposed ? default : _value.Span[_starts[index].._starts[index + 1]],
            shown: true
        );
    }

    private void Clear()
    {
        foreach (var line in Children.OfType<SecretPresenter>())
        {
            line.Show(null, shown: true);
        }
        Children.Clear();
        _lines = [];
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(_starts.AsSpan()));
        _layout.Clear();
    }

    private sealed class Peer(ShownSecret owner) : ControlAutomationPeer(owner)
    {
        protected override string? GetNameCore() => Messages.Get(UiText.ShownValue);

        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Text;

        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    }
}
