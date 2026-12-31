using Avalonia.Input;
using Avalonia.Input.Platform;

namespace QKeyhold.Ui.Secrets;

/// <summary>What a key did to a <see cref="SecretEditor"/>.</summary>
internal enum SecretKeyEffect
{
    /// <summary>Nothing; the key belongs to the owner of the field.</summary>
    None,

    /// <summary>It moved the caret or the selection, or was a key the field takes and ignores.</summary>
    Moved,

    /// <summary>It deleted text.</summary>
    Edited,

    /// <summary>The caller has to paste.</summary>
    Paste,
}

/// <summary>The editing keys, by the system's own list where it has one.</summary>
internal static class SecretKeys
{
    /// <summary>Carries out a key.</summary>
    /// <param name="editor">The text.</param>
    /// <param name="e">The key.</param>
    /// <param name="keys">The system's keys.</param>
    internal static SecretKeyEffect Press(
        SecretEditor editor,
        KeyEventArgs e,
        PlatformHotkeyConfiguration keys
    )
    {
        if (Matches(keys.Paste))
        {
            return SecretKeyEffect.Paste;
        }
        // Copy and Cut do nothing, as in the toolkit's password box.
        if (Matches(keys.Copy) || Matches(keys.Cut))
        {
            return SecretKeyEffect.Moved;
        }
        if (Matches(keys.SelectAll))
        {
            editor.SelectAll();
            return SecretKeyEffect.Moved;
        }
        if (e.Key is Key.Back or Key.Delete)
        {
            var word = e.KeyModifiers.HasFlag(keys.WholeWordTextActionModifiers);
            var place = e.Key == Key.Back ? editor.Left(word) : editor.Right(word);
            return editor.Delete(place) ? SecretKeyEffect.Edited : SecretKeyEffect.Moved;
        }
        return Move(editor, e, keys);

        bool Matches(List<KeyGesture> gestures) => gestures.Exists(gesture => gesture.Matches(e));
    }

    private static SecretKeyEffect Move(
        SecretEditor editor,
        KeyEventArgs e,
        PlatformHotkeyConfiguration keys
    )
    {
        var select = e.KeyModifiers.HasFlag(keys.SelectionModifiers);
        var held = e.KeyModifiers & ~keys.SelectionModifiers;
        var plain = held == KeyModifiers.None;
        var word = held == keys.WholeWordTextActionModifiers;
        var command = held == keys.CommandModifiers;
        // Without Shift an arrow key goes to the end of the selection first.
        var leaves = plain && !select && editor.Start != editor.End;
        int? place = e.Key switch
        {
            Key.Left when leaves => editor.Start,
            Key.Right when leaves => editor.End,
            Key.Left when plain || word => editor.Left(word),
            Key.Right when plain || word => editor.Right(word),
            // On macOS, where words have a key of their own, Cmd goes to the ends of the line.
            Key.Left when command => 0,
            Key.Right when command => editor.Text.Length,
            Key.Home when plain || command => 0,
            Key.End when plain || command => editor.Text.Length,
            _ => null,
        };
        if (place is not { } found)
        {
            return SecretKeyEffect.None;
        }
        editor.Move(found, select);
        return SecretKeyEffect.Moved;
    }
}
