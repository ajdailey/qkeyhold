using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Places the caret and selects with the mouse. A middle click pastes the primary selection, where
/// the system has one.
/// </summary>
internal sealed class SecretMouse
{
    private readonly SecretEditor _editor;
    private readonly SecretPresenter _line;
    private readonly Action _changed;
    private bool _selecting;

    /// <summary>Follows the mouse in a field.</summary>
    /// <param name="field">The field.</param>
    /// <param name="editor">Its text.</param>
    /// <param name="line">Where the text is drawn.</param>
    /// <param name="changed">Called after the caret or the selection moved.</param>
    /// <param name="paste">Pastes from a clipboard.</param>
    internal SecretMouse(
        Control field,
        SecretEditor editor,
        SecretPresenter line,
        Action changed,
        Action<IClipboard> paste
    )
    {
        (_editor, _line, _changed) = (editor, line, changed);
        field.PointerPressed += (_, e) => Press(e);
        field.PointerMoved += (_, e) => Move(e);
        field.PointerCaptureLost += (_, _) => _selecting = false;
        field.LostFocus += (_, _) => _selecting = false;
        field.PointerReleased += (_, e) =>
        {
            _selecting = false;
            if (
                e.InitialPressMouseButton == MouseButton.Middle
                && TopLevel.GetTopLevel(field)?.TryGetClipboard(ClipboardType.PrimarySelection)
                    is { } primary
            )
            {
                paste(primary);
                e.Handled = true;
            }
        };
    }

    private void Press(PointerPressedEventArgs e)
    {
        var place = _line.PlaceAt(e.GetPosition(_line));
        if (e.GetCurrentPoint(_line).Properties.IsLeftButtonPressed)
        {
            _selecting = e.ClickCount == 1;
            switch (e.ClickCount)
            {
                case 1:
                    _editor.Move(place, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                    break;
                case 2:
                    _editor.SelectWord(place);
                    break;
                default:
                    _editor.SelectAll();
                    break;
            }
        }
        else if (place < _editor.Start || place > _editor.End || _editor.Start == _editor.End)
        {
            _editor.Move(place, select: false);
        }
        _changed();
        e.Handled = true;
    }

    private void Move(PointerEventArgs e)
    {
        if (_selecting)
        {
            _editor.Move(_line.PlaceAt(e.GetPosition(_line)), select: true);
            _changed();
        }
    }
}
