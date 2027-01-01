using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Layout;
using QKeyhold.App.I18n;
using QKeyhold.Core.Security;

namespace QKeyhold.Ui.Databases;

/// <summary>A field of the details: its name, its value, and the buttons for it.</summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "HideValue disposes it, and so does the value itself when it leaves the window."
)]
internal sealed class FieldRow : StackPanel
{
    private readonly Control _name;
    private readonly Decorator _place;
    private readonly Control _value;
    private readonly FieldButton? _show;
    private ShownSecret? _shown;

    /// <summary>Creates a row.</summary>
    /// <param name="name">The name.</param>
    /// <param name="value">The value, or the dots for a hidden one.</param>
    /// <param name="isHidden">Whether it has a button to show the value.</param>
    /// <param name="isLong">Whether the value takes the whole width, with the buttons above it.</param>
    /// <param name="copy">Copies the value.</param>
    /// <param name="show">Shows the value or hides it.</param>
    internal FieldRow(
        Control name,
        Control value,
        bool isHidden,
        bool isLong,
        Action copy,
        Action show
    )
    {
        Spacing = 2;
        (_name, _value) = (name, value);
        _place = new Decorator { Child = value, VerticalAlignment = VerticalAlignment.Center };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        if (isHidden)
        {
            _show = new FieldButton(() => NameFor(IsShown ? UiText.HideNamed : UiText.ShowNamed));
            _show.Click += (_, _) => show();
            buttons.Children.Add(_show);
            Label();
        }
        Copy = new FieldButton(() => NameFor(UiText.CopyNamed))
        {
            Content = Mnemonics.Plain(Messages.Get(UiText.ButtonCopy)),
        };
        Copy.Click += (_, _) => copy();
        buttons.Children.Add(Copy);
        DockPanel.SetDock(buttons, Dock.Right);
        if (isLong)
        {
            Children.Add(new DockPanel { Children = { buttons, name } });
            Children.Add(_place);
        }
        else
        {
            Children.Add(name);
            Children.Add(new DockPanel { Children = { buttons, _place } });
        }
    }

    /// <summary>The button that copies.</summary>
    internal FieldButton Copy { get; }

    /// <summary>The button that shows and hides, or null.</summary>
    internal FieldButton? Show => _show;

    /// <summary>The value that shows in place of the dots, or null.</summary>
    internal ShownSecret? Shown => _shown;

    private bool IsShown => _shown is not null;

    /// <summary>Shows a value in place of the dots.</summary>
    /// <param name="value">The value; the row disposes it.</param>
    internal void ShowValue(SecretText value)
    {
        HideValue();
        _shown = new ShownSecret(value);
        _place.Child = _shown;
        Label();
    }

    /// <summary>Clears the value and shows the dots.</summary>
    internal void HideValue()
    {
        if (_shown is { } shown)
        {
            _shown = null;
            shown.Dispose();
            _place.Child = _value;
            Label();
        }
    }

    private void Label() =>
        _show?.Content = Messages.Get(IsShown ? UiText.ButtonHide : UiText.ButtonShow);

    /// <summary>The name can come from the database, so it is asked for and not kept.</summary>
    private string NameFor(UiText action) =>
        Messages.Format(action, (_name as TextCell)?.Spoken ?? (_name as TextBlock)?.Text ?? "");
}

/// <summary>A button whose name for a screen reader is made when it asks.</summary>
/// <param name="name">Makes the name.</param>
internal sealed class FieldButton(Func<string> name) : Button
{
    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(Button);

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this, name);

    private sealed class Peer(FieldButton owner, Func<string> name) : ButtonAutomationPeer(owner)
    {
        protected override string? GetNameCore() => name();
    }
}
