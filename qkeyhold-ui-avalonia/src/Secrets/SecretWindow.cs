using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Follows the focus of a field and its window. It reads properties, which change before any handler
/// of the focus events can fail.
/// </summary>
internal sealed class SecretWindow
{
    private readonly InputElement _field;
    private WindowBase? _window;
    private bool _attached;

    /// <summary>Follows a field.</summary>
    /// <param name="field">The field.</param>
    internal SecretWindow(InputElement field)
    {
        _field = field;
        field.PropertyChanged += OnChanged;
    }

    /// <summary>The focus, the window or its activity changed.</summary>
    internal event Action? Changed;

    /// <summary>True while the field has the focus and its window is active.</summary>
    internal bool IsTyping => _field.IsFocused && _window is { IsActive: true };

    /// <summary>True when the field has the focus and nothing tells whether that is active.</summary>
    internal bool IsUnknown => _field.IsFocused && _attached && _window is null;

    /// <summary>The field came under a top level.</summary>
    /// <param name="top">The top level. A popup is never active, so its window counts.</param>
    internal void Attach(TopLevel? top)
    {
        Leave();
        while (top is PopupRoot popup)
        {
            top = popup.ParentTopLevel;
        }
        _attached = true;
        _window = top as WindowBase;
        if (_window is not null)
        {
            _window.PropertyChanged += OnChanged;
        }
        Changed?.Invoke();
    }

    /// <summary>The field leaves its top level.</summary>
    internal void Detach()
    {
        Leave();
        Changed?.Invoke();
    }

    private void Leave()
    {
        _attached = false;
        if (_window is not null)
        {
            _window.PropertyChanged -= OnChanged;
            _window = null;
        }
    }

    private void OnChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        if (
            change.Property == InputElement.IsFocusedProperty
            || change.Property == WindowBase.IsActiveProperty
        )
        {
            Changed?.Invoke();
        }
    }
}
