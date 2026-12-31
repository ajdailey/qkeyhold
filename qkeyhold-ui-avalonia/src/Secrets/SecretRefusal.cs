namespace QKeyhold.Ui.Secrets;

/// <summary>Why a <see cref="SecretField"/> did not take a text. It then took no part of it.</summary>
internal enum SecretRefusal
{
    /// <summary>The field would hold more than its largest length.</summary>
    TooLong,

    /// <summary>The text has several lines.</summary>
    SeveralLines,

    /// <summary>The text has a control character or half of a character.</summary>
    ControlCharacter,

    /// <summary>The clipboard could not be read, or not in time.</summary>
    ClipboardFailed,
}

/// <summary>Says that a field did not take a text, without the text.</summary>
/// <param name="reason">The reason.</param>
internal sealed class SecretRefusedEventArgs(SecretRefusal reason) : EventArgs
{
    /// <summary>The reason.</summary>
    internal SecretRefusal Reason => reason;
}

/// <summary>Says that a paste ended, without the text.</summary>
/// <param name="taken">True when the field took a text.</param>
internal sealed class SecretPasteEndedEventArgs(bool taken) : EventArgs
{
    /// <summary>False after a refusal, an empty clipboard and a paste that was dropped.</summary>
    internal bool Taken => taken;
}
