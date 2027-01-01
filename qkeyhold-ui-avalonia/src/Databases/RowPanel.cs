using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using QKeyhold.App.View;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// The content of a <see cref="ScrollViewer"/> with lines for the rows on the screen only. The keyboard
/// focus is on the selected line, so that a screen reader reads it, or here while none is on the screen.
/// </summary>
internal abstract class RowPanel : Panel, ILogicalScrollable
{
    private const double _smallestHeight = 28;

    /// <summary>The lines are made in steps, so that a slow resize does not fill them all each time.</summary>
    private const int _step = 8;

    private const int _wheel = 3;

    private double _rowHeight = _smallestHeight;
    private Size _viewport;
    private double _offset;
    private int _selected = -1;
    private bool _focusIsOld;
    private bool _hadFocus;

    /// <summary>The row to show once the size is known.</summary>
    private int? _wanted;

    /// <summary>Creates an empty panel.</summary>
    protected RowPanel()
    {
        Focusable = true;
        ClipToBounds = true;
        Classes.Add("rows");
        LayoutUpdated += (_, _) => MoveFocus();
    }

    /// <summary>Raised with the row the user selects.</summary>
    internal event Action<int>? Selected;

    /// <inheritdoc/>
    public event EventHandler? ScrollInvalidated;

    /// <summary>The number of rows.</summary>
    internal abstract int Count { get; }

    /// <summary>The selected row, or -1.</summary>
    internal int SelectedIndex => _selected;

    /// <summary>The lines with a row.</summary>
    internal IEnumerable<RowView> Lines =>
        Children.OfType<RowView>().Where(line => line.Index >= 0);

    /// <inheritdoc/>
    public bool CanHorizontallyScroll { get; set; }

    /// <inheritdoc/>
    public bool CanVerticallyScroll { get; set; }

    /// <inheritdoc/>
    public bool IsLogicalScrollEnabled => true;

    /// <inheritdoc/>
    public Size ScrollSize => new(_rowHeight, _wheel * _rowHeight);

    /// <inheritdoc/>
    public Size PageScrollSize => _viewport;

    /// <inheritdoc/>
    public Size Extent => new(_viewport.Width, Count * _rowHeight);

    /// <inheritdoc/>
    public Size Viewport => _viewport;

    /// <inheritdoc/>
    public Vector Offset
    {
        get => new(0, _offset);
        set
        {
            var offset = Math.Clamp(value.Y, 0, Math.Max(0, Extent.Height - _viewport.Height));
            if (offset != _offset)
            {
                _offset = offset;
                Invalidate();
            }
        }
    }

    /// <inheritdoc/>
    public bool BringIntoView(Control target, Rect targetRect) => false;

    /// <inheritdoc/>
    public Control? GetControlInDirection(NavigationDirection direction, Control? from) => null;

    /// <inheritdoc/>
    public void RaiseScrollInvalidated(EventArgs e) => ScrollInvalidated?.Invoke(this, e);

    /// <summary>Takes the keyboard focus, for the selected line when it is on the screen.</summary>
    internal void TakeFocus()
    {
        var line = Lines.FirstOrDefault(each => each.Focusable);
        ((InputElement?)line ?? this).Focus();
        _focusIsOld = true;
        InvalidateMeasure();
    }

    /// <summary>Selects a row as the user does.</summary>
    /// <param name="index">The row; one outside is taken to the nearest.</param>
    internal void Choose(int index)
    {
        if (Count == 0)
        {
            return;
        }
        var chosen = Math.Clamp(index, 0, Count - 1);
        var isNew = chosen != _selected;
        Mark(chosen);
        ScrollTo(chosen);
        if (isNew)
        {
            Selected?.Invoke(chosen);
        }
    }

    /// <summary>Drops every line and every text.</summary>
    internal virtual void Clear()
    {
        if (IsKeyboardFocusWithin)
        {
            Focusable = true;
            Focus();
        }
        foreach (var line in Children.OfType<RowView>())
        {
            line.Clear();
        }
        Children.Clear();
        _selected = -1;
        Focusable = true;
        _offset = 0;
        Invalidate();
    }

    /// <summary>Scrolls as little as needed to show a row.</summary>
    /// <param name="index">The row.</param>
    internal void ScrollTo(int index)
    {
        if (_viewport.Height <= 0)
        {
            _wanted = index;
            return;
        }
        var top = index * _rowHeight;
        if (top < _offset)
        {
            Offset = new Vector(0, top);
        }
        else if (top + _rowHeight > _offset + _viewport.Height)
        {
            Offset = new Vector(0, top + _rowHeight - _viewport.Height);
        }
    }

    /// <summary>Takes other rows.</summary>
    /// <param name="selected">The selected row, or -1.</param>
    private protected void Renew(int selected)
    {
        foreach (var line in Children.OfType<RowView>())
        {
            line.Clear();
        }
        _wanted = null;
        // The list can be shorter than before.
        Offset = new Vector(0, _offset);
        Mark(selected);
        Invalidate();
    }

    /// <summary>Makes an empty line.</summary>
    private protected abstract RowView Create();

    /// <summary>Shows a row in a line.</summary>
    private protected abstract void Fill(RowView line, int index);

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new RowPanelPeer(this);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var viewport = new Size(
            double.IsFinite(availableSize.Width) ? availableSize.Width : 0,
            double.IsFinite(availableSize.Height) ? availableSize.Height : 0
        );
        var rowHeight = LineHeight();
        if (viewport != _viewport || rowHeight != _rowHeight)
        {
            var top = _selected * _rowHeight;
            if (_selected >= 0 && top >= _offset && top < _offset + _viewport.Height)
            {
                // The selected row stays on a screen that gets smaller.
                _wanted ??= _selected;
            }
            // The first row on the screen stays the first one with another size of the text.
            _offset *= rowHeight / _rowHeight;
            (_viewport, _rowHeight) = (viewport, rowHeight);
            _offset = Math.Clamp(_offset, 0, Math.Max(0, Extent.Height - viewport.Height));
            RaiseScrollInvalidated(EventArgs.Empty);
        }
        if (_wanted is { } wanted && viewport.Height > 0)
        {
            _wanted = null;
            ScrollTo(wanted);
        }
        FillLines();
        foreach (var line in Children)
        {
            line.Measure(new Size(viewport.Width, rowHeight));
        }
        return viewport;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var line in Children.OfType<RowView>())
        {
            line.Arrange(
                new Rect(
                    0,
                    (Math.Max(line.Index, 0) * _rowHeight) - _offset,
                    finalSize.Width,
                    _rowHeight
                )
            );
        }
        return finalSize;
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (
            change.Property == TextElement.FontSizeProperty
            || change.Property == TextElement.FontFamilyProperty
        )
        {
            InvalidateMeasure();
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.Handled && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            TakeFocus();
            if (IndexAt(e.GetPosition(this)) is { } index)
            {
                Choose(index);
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        var page = Math.Max(1, (int)(_viewport.Height / _rowHeight) - 1);
        int? target = e.Key switch
        {
            // Without a selection both start at the first row.
            Key.Down => _selected + 1,
            Key.Up => _selected - 1,
            Key.PageDown => _selected + page,
            Key.PageUp => _selected - page,
            Key.Home => 0,
            Key.End => Count - 1,
            _ => null,
        };
        if (target is { } index)
        {
            e.Handled = true;
            Choose(index);
        }
    }

    /// <summary>The row at a place, or null below the last one.</summary>
    private protected int? IndexAt(Point place) =>
        (int)((place.Y + _offset) / _rowHeight) is var index && index < Count ? index : null;

    private void Invalidate()
    {
        InvalidateMeasure();
        InvalidateArrange();
        RaiseScrollInvalidated(EventArgs.Empty);
    }

    private void Mark(int selected)
    {
        _selected = selected;
        _focusIsOld = true;
        InvalidateMeasure();
    }

    private double LineHeight()
    {
        var face = new Typeface(TextElement.GetFontFamily(this));
        using var line = new TextLayout("X", face, TextElement.GetFontSize(this), null);
        return Math.Max(_smallestHeight, Math.Ceiling(line.Height) + 8);
    }

    /// <summary>Gives each row on the screen a line. One that stays on the screen keeps its line.</summary>
    private void FillLines()
    {
        var first = (int)(_offset / _rowHeight);
        var needed =
            _viewport.Height > 0 ? (int)Math.Ceiling(_viewport.Height / _rowHeight) + 1 : 0;
        while (Children.Count < needed)
        {
            for (var i = 0; i < _step; i++)
            {
                Children.Add(Create());
            }
        }
        if (Children.Count == 0)
        {
            return;
        }
        // A line that is hidden now loses the focus before the next layout has ended.
        _hadFocus |= IsKeyboardFocusWithin;
        var lines = Children.Count;
        for (var index = first; index < first + lines; index++)
        {
            var line = (RowView)Children[index % lines];
            if (index >= Count || index >= first + needed)
            {
                if (line.Index >= 0)
                {
                    line.Clear();
                    _focusIsOld = true;
                }
                line.IsVisible = false;
                continue;
            }
            if (line.Index != index)
            {
                Fill(line, index);
                _focusIsOld = true;
            }
            line.IsSelected = index == _selected;
            line.IsVisible = true;
        }
    }

    /// <summary>
    /// Puts the focus on the line of the selected row after each layout, when it was on this panel or one of
    /// its lines.
    /// </summary>
    private void MoveFocus()
    {
        if (!_focusIsOld)
        {
            return;
        }
        _focusIsOld = false;
        var hadFocus = _hadFocus || IsKeyboardFocusWithin;
        _hadFocus = false;
        var selected = Lines.FirstOrDefault(line => line.Index == _selected);
        // First the new place, so that the focus is never nowhere.
        if (selected is null)
        {
            Focusable = true;
        }
        selected?.SetStop(true);
        if (hadFocus)
        {
            ((InputElement?)selected ?? this).Focus(NavigationMethod.Directional);
        }
        Focusable = selected is null;
        foreach (var line in Children.OfType<RowView>().Where(line => line != selected))
        {
            line.SetStop(false);
        }
    }
}

/// <summary>A panel for one kind of row.</summary>
/// <typeparam name="TRow">What a row has.</typeparam>
internal abstract class RowPanel<TRow> : RowPanel
{
    private IRows<TRow>? _rows;

    /// <inheritdoc/>
    internal override int Count => _rows?.Count ?? 0;

    /// <summary>The rows, or null.</summary>
    private protected IRows<TRow>? Rows => _rows;

    /// <summary>Shows other rows.</summary>
    /// <param name="rows">The rows.</param>
    /// <param name="selected">The selected row, or -1.</param>
    internal void Show(IRows<TRow> rows, int selected)
    {
        _rows = rows;
        Renew(selected);
    }

    /// <inheritdoc/>
    internal override void Clear()
    {
        _rows = null;
        base.Clear();
    }

    private protected override void Fill(RowView line, int index) =>
        ((RowView<TRow>)line).Show(index, _rows![index]);
}
