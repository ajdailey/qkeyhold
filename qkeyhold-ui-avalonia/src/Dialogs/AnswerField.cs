using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using QKeyhold.App.I18n;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Dialogs;

/// <summary>A field for a password with the notice under it.</summary>
internal sealed class AnswerField
{
    private readonly TextBlock _notice = new()
    {
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false,
    };

    /// <summary>What to say after the field lost its text.</summary>
    private readonly UiText _lost;

    /// <summary>Creates an empty field.</summary>
    /// <param name="label">Its label; <c>_</c> marks the access key.</param>
    /// <param name="lost">What to say after the field lost its text.</param>
    internal AnswerField(string label, UiText lost = UiText.SecretLost)
    {
        _lost = lost;
        Box = new SecretField
        {
            Texts = new SecretTexts(
                Messages.Get(UiText.SecretShow),
                Messages.Get(UiText.SecretPaste),
                Messages.Get(UiText.SecretShown),
                Messages.Get(UiText.SecretCapsLock)
            ),
        };
        View = new StackPanel { Spacing = 4, Children = { Box, _notice } };
        AutomationProperties.SetName(Box, Mnemonics.Plain(label));
        AutomationProperties.SetLiveSetting(_notice, AutomationLiveSetting.Polite);
        Box.Changed += (_, _) =>
        {
            // The change of the loss itself can come after TellLoss and is no new text.
            IsLost &= Box.State != SecretState.Edited;
            Tell(null);
        };
        Box.CapsLockChanged += (_, _) => Tell(null);
        Box.Refused += (_, e) => Tell(e.Reason);
    }

    /// <summary>What the user types into.</summary>
    internal SecretField Box { get; }

    /// <summary>The field and its notice.</summary>
    internal Control View { get; }

    /// <summary>
    /// True from <see cref="TellLoss"/> until the user enters a text. The empty field is no answer then.
    /// </summary>
    internal bool IsLost { get; private set; }

    /// <summary>After the field lost its text, lets the user start again and says so.</summary>
    internal void TellLoss()
    {
        if (Box.State == SecretState.Lost)
        {
            IsLost = true;
            Box.Clear();
            Tell(null);
        }
    }

    private void Tell(SecretRefusal? refusal)
    {
        string?[] lines =
        [
            refusal switch
            {
                null => null,
                SecretRefusal.TooLong => Messages.Format(UiText.SecretTooLong, Box.LargestLength),
                SecretRefusal.SeveralLines => Messages.Get(UiText.SecretSeveralLines),
                SecretRefusal.ControlCharacter => Messages.Get(UiText.SecretControlCharacter),
                _ => Messages.Get(UiText.SecretClipboardFailed),
            },
            IsLost ? Messages.Get(_lost) : null,
            Box.IsCapsLockOn ? Messages.Get(UiText.SecretCapsLock) : null,
            Box.HasInvisible ? Messages.Get(UiText.SecretInvisible) : null,
        ];
        _notice.Text = string.Join('\n', lines.Where(line => line is not null));
        _notice.IsVisible = _notice.Text.Length > 0;
    }
}
