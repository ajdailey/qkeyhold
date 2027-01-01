using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;

namespace QKeyhold.Ui.Databases;

/// <summary>
/// A line between two parts that the user drags, or moves with the arrow keys. It reports how far it went
/// from where it started; the owner moves the parts.
/// </summary>
internal sealed class Divider : Control
{
    /// <summary>The width of the place to grab, with the line in the middle.</summary>
    internal const double Grip = 9;

    private const double _keyStep = 16;

    private readonly bool _isUpright;
    private Point? _start;

    static Divider() =>
        AffectsRender<Divider>(
            TextElement.ForegroundProperty,
            InputElement.IsPointerOverProperty,
            InputElement.IsFocusedProperty
        );

    /// <summary>Creates a divider.</summary>
    /// <param name="isUpright">Whether it stands between a left and a right part.</param>
    /// <param name="name">What a screen reader says, or null for one the keyboard does not reach.</param>
    internal Divider(bool isUpright, string? name)
    {
        _isUpright = isUpright;
        Focusable = name is not null;
        Classes.Add("divider");
        Cursor = new Cursor(
            isUpright ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth
        );
        AutomationProperties.SetName(this, name);
    }

    /// <summary>Raised before the first <see cref="Moved"/>.</summary>
    internal event Action? Started;

    /// <summary>Raised with the distance from the start, to the right or down.</summary>
    internal event Action<double>? Moved;

    /// <summary>Raised once the user has let go.</summary>
    internal event Action? Ended;

    /// <inheritdoc/>
    public override void Render(DrawingContext context)
    {
        // Without a color the pointer would go through.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (TextElement.GetForeground(this) is not { } color)
        {
            return;
        }
        var width = IsFocused || IsPointerOver ? 3 : 1;
        var middle = Math.Floor((Grip - width) / 2);
        context.FillRectangle(
            color,
            _isUpright
                ? new Rect(middle, 0, width, Bounds.Height)
                : new Rect(0, middle, Bounds.Width, width)
        );
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            e.Handled = true;
            e.Pointer.Capture(this);
            _start = e.GetPosition(null);
            Started?.Invoke();
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_start is { } start)
        {
            var way = e.GetPosition(null) - start;
            Moved?.Invoke(_isUpright ? way.X : way.Y);
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        End();
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        End();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var (back, on) = _isUpright ? (Key.Left, Key.Right) : (Key.Up, Key.Down);
        if (!e.Handled && e.KeyModifiers == KeyModifiers.None && (e.Key == back || e.Key == on))
        {
            e.Handled = true;
            Started?.Invoke();
            Moved?.Invoke(e.Key == on ? _keyStep : -_keyStep);
            Ended?.Invoke();
        }
    }

    private void End()
    {
        if (_start is not null)
        {
            _start = null;
            Ended?.Invoke();
        }
    }

    private sealed class Peer(Divider owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() =>
            AutomationControlType.Separator;
    }
}
