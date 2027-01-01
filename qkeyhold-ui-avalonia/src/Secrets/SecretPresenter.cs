using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Threading;

namespace QKeyhold.Ui.Secrets;

/// <summary>Gives a secret text to draw. It is read again for each picture and not kept.</summary>
internal delegate ReadOnlySpan<char> SecretSource();

/// <summary>
/// Draws one line of secret text, or a mark for each of its characters, with a caret and a
/// selection. It takes no input and does not know who holds the text, so it can also show a
/// text that is not edited.
/// </summary>
internal sealed class SecretPresenter : Control
{
    /// <summary>The color of the selection.</summary>
    internal static readonly StyledProperty<IBrush?> SelectionBrushProperty =
        AvaloniaProperty.Register<SecretPresenter, IBrush?>(nameof(SelectionBrush));

    private static readonly TimeSpan _blink = TimeSpan.FromMilliseconds(500);

    private readonly SecretLayout _layout = new();
    private readonly DispatcherTimer _timer = new() { Interval = _blink };

    /// <summary>A visual of its own, so that a blink does not draw the text again.</summary>
    private readonly Border _caret = new() { IsVisible = false, IsHitTestVisible = false };

    private readonly SecretFonts? _fonts;
    private SecretGlyphs? _glyphs;
    private SecretSource? _source;
    private bool _shown;
    private bool _active;
    private (int Start, int End, int Caret) _selection;
    private double _scroll;

    static SecretPresenter()
    {
        ClipToBoundsProperty.OverrideDefaultValue<SecretPresenter>(true);
        AffectsRender<SecretPresenter>(SelectionBrushProperty, TextElement.ForegroundProperty);
        AffectsMeasure<SecretPresenter>(
            TextElement.FontFamilyProperty,
            TextElement.FontSizeProperty,
            TextElement.FontStyleProperty,
            TextElement.FontWeightProperty,
            TextElement.FontStretchProperty
        );
    }

    /// <summary>Creates a presenter without a text.</summary>
    public SecretPresenter()
        : this(null) { }

    /// <summary>Creates one line of a text with several.</summary>
    /// <param name="fonts">Shared by the lines.</param>
    internal SecretPresenter(SecretFonts? fonts)
    {
        _fonts = fonts;
        VisualChildren.Add(_caret);
        _timer.Tick += (_, _) => _caret.IsVisible = !_caret.IsVisible;
    }

    /// <summary>The color of the selection.</summary>
    public IBrush? SelectionBrush
    {
        get => GetValue(SelectionBrushProperty);
        set => SetValue(SelectionBrushProperty, value);
    }

    /// <summary>How many characters the last change of the text measured.</summary>
    internal int Measured { get; private set; }

    /// <summary>The place of the caret.</summary>
    internal Rect CaretBounds { get; private set; }

    /// <summary>
    /// The place of the caret for other programs. In front of hidden text it does not move, as it
    /// would tell the length.
    /// </summary>
    internal Rect ToldCaretBounds => _shown ? CaretBounds : CaretBounds.WithX(0);

    /// <summary>How far the text is scrolled to the left.</summary>
    internal double Scroll => _scroll;

    /// <summary>True while the caret blinks.</summary>
    internal bool IsBlinking => _timer.IsEnabled;

    /// <summary>The number of marks or characters.</summary>
    internal int Count => _layout.Count;

    /// <summary>The text runs from left to right in every window.</summary>
    protected override bool BypassFlowDirectionPolicies => true;

    private SecretGlyphs Glyphs =>
        _glyphs ??= new SecretGlyphs(
            new Typeface(
                TextElement.GetFontFamily(this),
                TextElement.GetFontStyle(this),
                TextElement.GetFontWeight(this),
                TextElement.GetFontStretch(this)
            ),
            TextElement.GetFontSize(this),
            fonts: _fonts
        );

    /// <summary>Shows a text. Call it again after each change of the text.</summary>
    /// <param name="source">Gives the text; null shows none.</param>
    /// <param name="shown">False to draw a mark for each character.</param>
    /// <param name="kept">
    /// How many units at the start and at the end did not change since the last call.
    /// </param>
    internal void Show(SecretSource? source, bool shown, (int Start, int End) kept = default)
    {
        if (shown != _shown)
        {
            kept = default;
        }
        (_source, _shown) = (source, shown);
        Refresh(kept);
    }

    /// <summary>Places the caret and the selection.</summary>
    /// <param name="start">The start of the selection.</param>
    /// <param name="end">Its end.</param>
    /// <param name="caret">The caret.</param>
    /// <param name="active">True to show both.</param>
    internal void Select(int start, int end, int caret, bool active)
    {
        (_selection, _active) = ((start, end, caret), active);
        PlaceCaret();
        InvalidateVisual();
    }

    /// <summary>Returns the place in the text that is nearest to a point.</summary>
    /// <param name="point">The point in this control.</param>
    internal int PlaceAt(Point point) => _layout.Nearest(point.X + _scroll);

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        if (
            _layout.Count == 0
            || _source is null
            || TextElement.GetForeground(this) is not { } brush
        )
        {
            return;
        }
        var (start, end, _) = _selection;
        if (_active && start != end && SelectionBrush is { } selection)
        {
            var left = _layout.Left(start);
            context.FillRectangle(
                selection,
                new Rect(left - _scroll, 0, _layout.Left(end) - left, Bounds.Height)
            );
        }
        var text = _source();
        for (var character = 0; character < _layout.Count; character++)
        {
            var (place, left) = _layout[character];
            var (next, right) = _layout[character + 1];
            if (left - _scroll > Bounds.Width)
            {
                break;
            }
            if (right - _scroll >= 0)
            {
                Glyphs.Draw(
                    context,
                    brush,
                    _shown ? text : SecretGlyphs.Mark,
                    _shown ? place : 0,
                    _shown ? next - place : SecretGlyphs.Mark.Length,
                    new Point(left - _scroll, Glyphs.Baseline),
                    Bounds.Width
                );
            }
        }
    }

    /// <summary>Asks for no width of its own, as it would tell the length of the text.</summary>
    protected override Size MeasureOverride(Size availableSize) => new(0, Glyphs.Height);

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        PlaceCaret(finalSize);
        return finalSize;
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextElement.ForegroundProperty)
        {
            _caret.Background = change.GetNewValue<IBrush?>();
        }
        else if (
            change.Property == TextElement.FontFamilyProperty
            || change.Property == TextElement.FontSizeProperty
            || change.Property == TextElement.FontStyleProperty
            || change.Property == TextElement.FontWeightProperty
            || change.Property == TextElement.FontStretchProperty
        )
        {
            _glyphs = null;
            Refresh(kept: default);
        }
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void Refresh((int Start, int End) kept)
    {
        var text = _source is null ? default : _source();
        if (text.IsEmpty)
        {
            _layout.Clear();
        }
        else
        {
            Measured = _layout.Measure(text, Glyphs, _shown, kept);
        }
        PlaceCaret();
        InvalidateVisual();
    }

    private void PlaceCaret() => PlaceCaret(Bounds.Size);

    /// <summary>Scrolls the caret into view, places it and starts its blinking again.</summary>
    private void PlaceCaret(Size size)
    {
        var left = _layout.Left(_selection.Caret);
        var room = Math.Max(0, size.Width - 1);
        // No gap stays at the right when the text got shorter.
        var scroll = Math.Clamp(_scroll, 0, Math.Max(0, _layout.Width - room));
        scroll = Math.Clamp(scroll, Math.Max(0, left - room), left);
        if (scroll != _scroll)
        {
            _scroll = scroll;
            InvalidateVisual();
        }
        CaretBounds = new Rect(left - scroll, 0, 1, size.Height);
        _caret.Measure(CaretBounds.Size);
        _caret.Arrange(CaretBounds);
        _timer.Stop();
        _caret.IsVisible = _active;
        if (_active)
        {
            _timer.Start();
        }
    }

    /// <summary>Leaves out the caret, whose place would tell the length of the text.</summary>
    private sealed class Peer(SecretPresenter owner) : NoneAutomationPeer(owner)
    {
        /// <inheritdoc/>
        protected override IReadOnlyList<AutomationPeer>? GetChildrenCore() => null;
    }
}
