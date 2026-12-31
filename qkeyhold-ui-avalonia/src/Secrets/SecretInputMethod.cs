using Avalonia;
using Avalonia.Input.TextInput;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Connects a <see cref="SecretField"/> with the system's input method, which dead keys need on
/// macOS. It tells the method nothing about the text, and where the caret is only while the text shows.
/// </summary>
/// <param name="presenter">Draws the text.</param>
internal sealed class SecretInputMethod(SecretPresenter presenter) : TextInputMethodClient
{
    /// <inheritdoc/>
    public override Visual TextViewVisual => presenter;

    /// <summary>True, or the method would show what it composes in a window of its own.</summary>
    public override bool SupportsPreedit => true;

    /// <inheritdoc/>
    public override bool SupportsSurroundingText => false;

    /// <inheritdoc/>
    public override string SurroundingText => "";

    /// <inheritdoc/>
    public override Rect CursorRectangle => presenter.ToldCaretBounds;

    /// <inheritdoc/>
    public override TextSelection Selection
    {
        get => default;
        set { }
    }

    /// <summary>True while a text is composed. Its keys belong to the input method.</summary>
    internal bool IsComposing { get; private set; }

    /// <summary>Takes no copy of the composed text; the field shows it once it is complete.</summary>
    /// <param name="preeditText">The text, or null.</param>
    public override void SetPreeditText(string? preeditText) =>
        IsComposing = !string.IsNullOrEmpty(preeditText);

    /// <summary>Tells the input method that the caret moved.</summary>
    internal void CaretMoved() => RaiseCursorRectangleChanged();

    /// <summary>Drops a text that is not complete.</summary>
    internal void Reset()
    {
        if (IsComposing)
        {
            IsComposing = false;
            RequestReset();
        }
    }
}
