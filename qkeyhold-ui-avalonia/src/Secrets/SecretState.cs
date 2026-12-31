namespace QKeyhold.Ui.Secrets;

/// <summary>Whose text a <see cref="SecretField"/> holds.</summary>
internal enum SecretState
{
    /// <summary>What the owner left there: a loaded text, or nothing after a clear.</summary>
    Untouched,

    /// <summary>The user changed the text, or deleted it.</summary>
    Edited,

    /// <summary>
    /// The field left its window and cleared a text itself. It stays so when the user types: the
    /// owner loads the text again or saves nothing.
    /// </summary>
    Lost,
}
