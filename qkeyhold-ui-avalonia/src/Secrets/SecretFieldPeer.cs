using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Tells a screen reader that a field takes a password, its name, and whether the text shows or
/// Caps Lock is on. It never gives the text or its length, also not while the text shows.
/// </summary>
/// <param name="owner">The field.</param>
internal sealed class SecretFieldPeer(SecretField owner)
    : ControlAutomationPeer(owner),
        IValueProvider
{
    private string? _told = owner.StateText;

    /// <inheritdoc/>
    public bool IsReadOnly => false;

    /// <summary>Always empty, as for a password field of Windows.</summary>
    public string Value => "";

    /// <summary>
    /// Takes a text into an empty field, by the rules of a paste. A program that adds a character
    /// sets the value it read with the character in it. As it read nothing, it would replace the
    /// password, so a field with a text refuses.
    /// </summary>
    /// <param name="value">The text.</param>
    /// <exception cref="ElementNotEnabledException">The field is disabled or has a text.</exception>
    /// <exception cref="ArgumentException">The rules of a paste refuse the text.</exception>
    public void SetValue(string? value)
    {
        if (!owner.IsEffectivelyEnabled || !owner.IsEmpty)
        {
            throw new ElementNotEnabledException();
        }
        if (!string.IsNullOrEmpty(value) && !owner.Enter(value))
        {
            throw new ArgumentException("The field does not take this text", nameof(value));
        }
    }

    /// <summary>Announces that the text shows or Caps Lock is on.</summary>
    internal void StateChanged()
    {
        var (before, now) = (_told, GetHelpText());
        if (before != now)
        {
            _told = now;
            RaisePropertyChangedEvent(AutomationElementIdentifiers.HelpTextProperty, before, now);
        }
    }

    /// <inheritdoc/>
    protected override string? GetHelpTextCore() =>
        (base.GetHelpTextCore(), owner.StateText) switch
        {
            ({ Length: > 0 } help, { Length: > 0 } state) => $"{help} {state}",
            (var help, null or "") => help,
            (_, var state) => state,
        };

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() =>
        AutomationControlType.Edit;

    /// <summary>True also while the text shows, so that a screen reader does not speak each key.</summary>
    protected override bool IsPasswordCore() => true;

    /// <inheritdoc/>
    protected override bool IsContentElementCore() => true;

    /// <inheritdoc/>
    protected override bool IsControlElementCore() => true;
}
