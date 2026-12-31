using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace QKeyhold.Ui.Secrets;

/// <summary>Connects the button that shows the text with its field.</summary>
internal sealed class SecretSwitch
{
    private readonly ToggleButton _button;
    private readonly Control _show;
    private readonly Control _hide;

    /// <summary>Connects a button.</summary>
    /// <param name="field">The field.</param>
    /// <param name="button">The button.</param>
    /// <param name="show">Its picture while the text is hidden.</param>
    /// <param name="hide">Its picture while the text shows.</param>
    internal SecretSwitch(SecretField field, ToggleButton button, Control show, Control hide)
    {
        (_button, _show, _hide) = (button, show, hide);
        button.IsCheckedChanged += (_, _) =>
            field.SetCurrentValue(SecretField.IsShownProperty, button.IsChecked == true);
        // After a click on the button the user types on; the Tab key can stay on the button.
        var clicked = false;
        button.GotFocus += (_, e) => clicked = e.NavigationMethod == NavigationMethod.Pointer;
        button.Click += (_, _) =>
        {
            if (clicked)
            {
                field.Focus();
            }
        };
    }

    /// <summary>Names the button.</summary>
    /// <param name="name">The name.</param>
    internal void Name(string? name)
    {
        AutomationProperties.SetName(_button, name);
        ToolTip.SetTip(_button, name);
    }

    /// <summary>Follows the field.</summary>
    /// <param name="shown">Whether the text shows.</param>
    internal void Follow(bool shown)
    {
        _button.IsChecked = shown;
        (_show.IsVisible, _hide.IsVisible) = (!shown, shown);
    }
}
