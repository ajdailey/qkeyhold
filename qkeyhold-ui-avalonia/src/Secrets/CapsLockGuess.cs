using System.Buffers;
using System.Text;
using Avalonia.Input;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Tells from the typed letters whether Caps Lock is on, as the toolkit does not report it. The
/// answer is known after the first letter typed without Shift.
/// </summary>
/// <param name="changed">Called after <see cref="IsOn"/> changed.</param>
internal sealed class CapsLockGuess(Action changed)
{
    private bool? _shift;

    /// <summary>True when Caps Lock is on, false when it is off or not known.</summary>
    internal bool IsOn
    {
        get;
        private set
        {
            if (field != value)
            {
                field = value;
                changed();
            }
        }
    }

    /// <summary>Takes a key.</summary>
    /// <param name="key">The key.</param>
    /// <param name="held">The keys held with it.</param>
    internal void Press(Key key, KeyModifiers held)
    {
        _shift = (held & ~KeyModifiers.Shift) == 0 ? held.HasFlag(KeyModifiers.Shift) : null;
        if (key == Key.CapsLock)
        {
            IsOn = false;
        }
    }

    /// <summary>Takes the text of the last key.</summary>
    /// <param name="text">The text.</param>
    internal void Type(ReadOnlySpan<char> text)
    {
        var held = _shift;
        _shift = null;
        if (
            held is { } shift
            && Rune.DecodeFromUtf16(text, out var letter, out var used) == OperationStatus.Done
            && used == text.Length
            && (Rune.IsUpper(letter) || Rune.IsLower(letter))
        )
        {
            // macOS types a capital with both Shift and Caps Lock, so that says nothing.
            IsOn = Rune.IsUpper(letter) ? !shift || IsOn : shift;
        }
    }
}
