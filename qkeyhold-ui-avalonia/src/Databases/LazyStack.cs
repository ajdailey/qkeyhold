using Avalonia;
using Avalonia.Controls;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// Controls one below the other, made when they come near the screen: a file can have hundreds of fields, and
/// each has buttons. A short list is made at once, so that a screen reader finds all of it.
/// </summary>
internal sealed class LazyStack : Panel
{
    /// <summary>The most controls that are made at once.</summary>
    internal const int Short = 20;

    /// <summary>How far outside the screen they are ready.</summary>
    private const double _near = 100;

    /// <summary>The height of a control until it is made.</summary>
    private const double _guess = 48;

    private readonly Func<int, Control> _create;
    private readonly Control?[] _items;
    private readonly double[] _heights;
    private Rect _view = new(0, 0, 0, 1);

    /// <summary>Creates a stack.</summary>
    /// <param name="count">The number of controls.</param>
    /// <param name="create">Makes the one with a number.</param>
    internal LazyStack(int count, Func<int, Control> create)
    {
        _create = create;
        (_items, _heights) = (new Control?[count], new double[count]);
        for (var i = 0; i < count; i++)
        {
            if (count <= Short)
            {
                Make(i);
            }
            else
            {
                _heights[i] = _guess;
            }
        }
        if (count > Short)
        {
            EffectiveViewportChanged += (_, e) => Follow(e.EffectiveViewport);
        }
    }

    /// <summary>The space between two controls.</summary>
    internal double Spacing { get; init; }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var free = new Size(availableSize.Width, double.PositiveInfinity);
        var (top, width) = (0.0, 0.0);
        for (var i = 0; i < _items.Length; i++)
        {
            if (
                _items[i] is null
                && top < _view.Bottom + _near
                && top + _heights[i] > _view.Top - _near
                && TextTurn.HasTime(this)
            )
            {
                Make(i);
            }
            if (_items[i] is { } item)
            {
                item.Measure(free);
                _heights[i] = item.DesiredSize.Height;
                width = Math.Max(width, item.DesiredSize.Width);
            }
            top += _heights[i] + Spacing;
        }
        return new Size(width, Math.Max(0, top - Spacing));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var top = 0.0;
        for (var i = 0; i < _items.Length; i++)
        {
            _items[i]?.Arrange(new Rect(0, top, finalSize.Width, _heights[i]));
            top += _heights[i] + Spacing;
        }
        return finalSize;
    }

    private void Make(int index)
    {
        var item = _create(index);
        _items[index] = item;
        // In their order, for the Tab key.
        Children.Insert(_items.Take(index).Count(each => each is not null), item);
    }

    private void Follow(Rect view)
    {
        if (view != _view && view.Height > 0)
        {
            _view = view;
            InvalidateMeasure();
        }
    }
}
