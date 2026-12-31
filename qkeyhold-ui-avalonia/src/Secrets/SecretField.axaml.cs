using System.Buffers;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.VisualTree;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// A field for a password, passphrase or key. The characters go straight into memory that is
/// cleared; no property, event or exception carries them. The owner takes them with
/// <see cref="Take"/>. Enter, Escape and Tab go on to the owner. The field cannot copy, cut or
/// undo.
/// </summary>
[PseudoClasses(":error")]
internal sealed partial class SecretField : UserControl
{
    /// <summary>Whether the text shows.</summary>
    internal static readonly StyledProperty<bool> IsShownProperty = AvaloniaProperty.Register<
        SecretField,
        bool
    >(nameof(IsShown));

    /// <summary>Whether the owner found the text wrong.</summary>
    internal static readonly StyledProperty<bool> HasErrorProperty = AvaloniaProperty.Register<
        SecretField,
        bool
    >(nameof(HasError));

    private readonly SecretEditor _editor = new();
    private readonly CapsLockGuess _capsLock;
    private readonly SecretInputMethod _inputMethod;
    private readonly SecretPaste _paste;
    private readonly SecretWindow _window;
    private readonly SecretMenu _menu;
    private readonly SecretSwitch _switch;

    static SecretField()
    {
        TextInputOptions.ContentTypeProperty.OverrideDefaultValue<SecretField>(
            TextInputContentType.Password
        );
        TextInputOptions.IsSensitiveProperty.OverrideDefaultValue<SecretField>(true);
        TextInputOptions.ShowSuggestionsProperty.OverrideDefaultValue<SecretField>(false);
        TextInputOptions.AutoCapitalizationProperty.OverrideDefaultValue<SecretField>(false);
    }

    /// <summary>Creates an empty field that hides its text.</summary>
    public SecretField()
        : this(OsTraits.Current, OsTraits.Current.SecureKeyboard) { }

    /// <summary>Creates an empty field that hides its text.</summary>
    /// <param name="os">The platform's values.</param>
    /// <param name="keyboard">Keeps typed keys from other programs.</param>
    internal SecretField(OsTraits os, SecureKeyboard keyboard)
    {
        InitializeComponent();
        _capsLock = new CapsLockGuess(() =>
        {
            StateChanged();
            CapsLockChanged?.Invoke(this, EventArgs.Empty);
        });
        _window = new SecretWindow(this);
        _ = new SecureEntry(_window, keyboard);
        _inputMethod = new SecretInputMethod(Line);
        _ = new InputMethodSwitch(this, _window, _inputMethod, os.DeadKeysNeedInputMethod);
        if (os.DeadKeysNeedInputMethod)
        {
            _ = new SecretHeldKey(this, _window, _inputMethod);
        }
        _ = new SecretMouse(this, _editor, Line, ShowSelection, clipboard =>
            _ = PasteAsync(clipboard)
        );
        _paste = new SecretPaste(
            () => IsEffectivelyEnabled,
            text => text is not null && Insert(text),
            () => Refuse(SecretRefusal.ClipboardFailed),
            EndPaste
        );
        Line.Show(() => _editor.Text, shown: false);
        _switch = new SecretSwitch(this, Switch, ShowIcon, HideIcon);
        _menu = new SecretMenu(() => _ = PasteAsync());
        _menu.Closed += (_, _) => ShowSelection();
        ContextFlyout = _menu;
    }

    /// <summary>The text changed. It says nothing about the text.</summary>
    internal event EventHandler? Changed;

    /// <summary>
    /// The user typed, deleted or started a paste, or another program filled in a text. The end of
    /// a paste does not raise it.
    /// </summary>
    internal event EventHandler? UserEdited;

    /// <summary>A text was not taken.</summary>
    internal event EventHandler<SecretRefusedEventArgs>? Refused;

    /// <summary>A paste ended, after <see cref="Changed"/> or <see cref="Refused"/>.</summary>
    internal event EventHandler<SecretPasteEndedEventArgs>? PasteEnded;

    /// <summary><see cref="IsCapsLockOn"/> changed.</summary>
    internal event EventHandler? CapsLockChanged;

    /// <summary>True while the text shows; false at first and after each clear and load.</summary>
    internal bool IsShown
    {
        get => GetValue(IsShownProperty);
        set => SetValue(IsShownProperty, value);
    }

    /// <summary>True to show the field as wrong.</summary>
    internal bool HasError
    {
        get => GetValue(HasErrorProperty);
        set => SetValue(HasErrorProperty, value);
    }

    /// <summary>
    /// The largest length in UTF-16 units of what the user enters. A text that would be longer is
    /// refused as a whole.
    /// </summary>
    internal int LargestLength
    {
        get => Editor.LargestLength;
        set => Editor.LargestLength = value;
    }

    /// <summary>True without a text.</summary>
    internal bool IsEmpty => Editor.IsEmpty;

    /// <summary>Whose text it is. The owner saves only what the user edited.</summary>
    internal SecretState State { get; private set; }

    /// <summary>True when the text has a character the user cannot see, such as a zero-width space.</summary>
    internal bool HasInvisible => SecretInvisible.IsIn(Editor.Text);

    /// <summary>True while a pasted text is on its way. The owner waits for <see cref="PasteEnded"/>.</summary>
    internal bool IsPasting => _paste.IsRunning;

    /// <summary>How long a paste waits for the clipboard; then it is refused.</summary>
    internal TimeSpan PasteBound
    {
        get => _paste.Bound;
        set => _paste.Bound = value;
    }

    /// <summary>True when the typed letters show that Caps Lock is on.</summary>
    internal bool IsCapsLockOn => _capsLock.IsOn;

    /// <summary>The words of the field. The owner sets them.</summary>
    internal SecretTexts? Texts
    {
        get;
        set
        {
            VerifyAccess();
            field = value;
            _switch.Name(value?.Switch);
            _menu.PasteName = value?.Paste;
        }
    }

    /// <summary>The text for a caller on the UI thread. On another one it throws.</summary>
    private SecretEditor Editor
    {
        get
        {
            VerifyAccess();
            return _editor;
        }
    }

    /// <summary>What a screen reader says about the state of the field, or null.</summary>
    internal string? StateText => Texts?.State(IsShown, IsCapsLockOn);

    /// <summary>Hands the text to the caller, who disposes it, and clears the field.</summary>
    /// <exception cref="InvalidOperationException">
    /// A paste is on its way, so the text is not complete.
    /// </exception>
    internal SecretText Take()
    {
        var editor = Editor;
        if (IsPasting)
        {
            throw new InvalidOperationException("A paste has not ended");
        }
        var secret = editor.Copy();
        try
        {
            Clear();
            return secret;
        }
        catch
        {
            // A handler of Changed failed, so nobody receives the copy.
            secret.Dispose();
            throw;
        }
    }

    /// <summary>Clears and hides the text. A paste that still waits for the clipboard is dropped.</summary>
    internal void Clear()
    {
        VerifyAccess();
        var (changed, dropped) = Forget();
        State = SecretState.Untouched;
        Tell(changed, dropped);
    }

    /// <summary>
    /// Puts a stored text in place of all that is there, exactly as it is, and hides it. Line ends,
    /// control characters and a length over <see cref="LargestLength"/> are taken.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>
    /// False when it has more than <see cref="SecretEditor.LargestLoaded"/> units. The field is then
    /// as it was, so the caller must not save what is in it.
    /// </returns>
    internal bool Load(ReadOnlySpan<char> text)
    {
        if (!Editor.Load(text))
        {
            return false;
        }
        State = SecretState.Untouched;
        var dropped = _paste.Drop();
        _inputMethod.Reset();
        SetCurrentValue(IsShownProperty, false);
        Show();
        Tell(changed: true, dropped);
        return true;
    }

    /// <summary>Lets the caller look at the text, such as to rate it. It keeps no copy.</summary>
    /// <param name="value">Passed on.</param>
    /// <param name="read">Reads the text.</param>
    internal void Read<T>(T value, ReadOnlySpanAction<char, T> read) => Editor.Read(value, read);

    /// <summary>Compares two fields, such as a new password and its repetition.</summary>
    /// <param name="other">The other field.</param>
    internal bool HasSameText(SecretField other) => Editor.HasSameText(other.Editor);

    /// <summary>Puts a text the user did not type in place of the selection.</summary>
    /// <param name="text">The text.</param>
    /// <returns>False when it was refused or empty.</returns>
    internal bool Enter(ReadOnlySpan<char> text)
    {
        TellEdit();
        return Insert(text);
    }

    /// <summary>Selects the text.</summary>
    internal void SelectAll()
    {
        Editor.SelectAll();
        ShowSelection();
    }

    /// <summary>Puts the clipboard's text in place of the selection. The task does not fail.</summary>
    internal Task PasteAsync()
    {
        VerifyAccess();
        return PasteAsync(TopLevel.GetTopLevel(this)?.Clipboard);
    }

    /// <summary>Puts a text that comes later in place of the selection. The task does not fail.</summary>
    /// <param name="read">Reads the text; null when there is none.</param>
    internal Task PasteAsync(Func<Task<string?>> read)
    {
        TellEdit();
        return _paste.RunAsync(read);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new SecretFieldPeer(this);

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsShownProperty)
        {
            var shown = change.GetNewValue<bool>();
            _editor.IsOneWord = !shown;
            _switch.Follow(shown);
            Show();
            StateChanged();
        }
        else if (change.Property == HasErrorProperty)
        {
            PseudoClasses.Set(":error", change.GetNewValue<bool>());
        }
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window.Attach(TopLevel.GetTopLevel(this));
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _window.Detach();
        var (changed, dropped) = Forget();
        if (changed)
        {
            State = SecretState.Lost;
        }
        base.OnDetachedFromVisualTree(e);
        if (changed || dropped)
        {
            // A handler that fails here would keep the toolkit from taking the other fields out.
            SecretLater.Run(() => Tell(changed, dropped));
        }
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (IsFocused && e.NavigationMethod == NavigationMethod.Tab)
        {
            _editor.SelectAll();
        }
        ShowSelection();
    }

    /// <inheritdoc/>
    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        ShowSelection();
    }

    /// <inheritdoc/>
    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        // Text for the switch comes past here too.
        if (e.Handled || !IsFocused || e.Text is not { Length: > 0 } text)
        {
            return;
        }
        e.Handled = true;
        if (text.Length == 1 && char.IsControl(text[0]))
        {
            return;
        }
        _capsLock.Type(text);
        TellEdit();
        var version = _editor.Version;
        Entered(version, _editor.Type(text));
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsFocused || _inputMethod.IsComposing)
        {
            return;
        }
        _capsLock.Press(e.Key, e.KeyModifiers);
        if (this.GetPlatformSettings()?.HotkeyConfiguration is not { } keys)
        {
            return;
        }
        var effect = SecretKeys.Press(_editor, e, keys);
        e.Handled = effect != SecretKeyEffect.None;
        if (effect == SecretKeyEffect.Paste)
        {
            _ = PasteAsync();
        }
        else if (effect == SecretKeyEffect.Edited)
        {
            try
            {
                TellEdit();
            }
            finally
            {
                // The text is deleted, and the marks must follow it.
                Edited();
            }
        }
        else if (e.Handled)
        {
            ShowSelection();
        }
    }

    private Task PasteAsync(IClipboard? clipboard) =>
        clipboard is null ? Task.CompletedTask : PasteAsync(clipboard.TryGetTextAsync);

    /// <summary>Clears the field without a word to the owner.</summary>
    /// <returns>Whether there was a text, and whether a paste was dropped.</returns>
    private (bool Changed, bool Dropped) Forget()
    {
        var version = _editor.Version;
        _editor.Clear();
        var dropped = _paste.Drop();
        _inputMethod.Reset();
        SetCurrentValue(IsShownProperty, false);
        Show();
        return (version != _editor.Version, dropped);
    }

    /// <summary>Tells both, also when a handler fails: the owner's Enter can wait for the paste.</summary>
    private void Tell(bool changed, bool dropped)
    {
        try
        {
            if (changed)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            if (dropped)
            {
                EndPaste(taken: false);
            }
        }
    }

    private void TellEdit()
    {
        VerifyAccess();
        UserEdited?.Invoke(this, EventArgs.Empty);
    }

    private bool Insert(ReadOnlySpan<char> text)
    {
        var version = _editor.Version;
        var refusal = _editor.Insert(text);
        // A refused text can take out a half that waited, which is a change too.
        var taken = refusal is null && version != _editor.Version;
        Entered(version, refusal);
        return taken;
    }

    private void Entered(int version, SecretRefusal? refusal)
    {
        if (version != _editor.Version)
        {
            Edited();
        }
        if (refusal is { } reason)
        {
            Refuse(reason);
        }
    }

    private void Edited()
    {
        // A loss stays until the owner acts: it would save what was typed since as the whole text.
        if (State != SecretState.Lost)
        {
            State = SecretState.Edited;
        }
        Show();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void EndPaste(bool taken) =>
        PasteEnded?.Invoke(this, new SecretPasteEndedEventArgs(taken));

    private void Refuse(SecretRefusal reason) =>
        Refused?.Invoke(this, new SecretRefusedEventArgs(reason));

    private void Show()
    {
        Line.Show(() => _editor.Text, IsShown, _editor.TakeKept());
        ShowSelection();
    }

    private void ShowSelection()
    {
        Line.Select(_editor.Start, _editor.End, _editor.Caret, IsFocused || _menu.IsOpen);
        _inputMethod.CaretMoved();
    }

    private void StateChanged() =>
        (ControlAutomationPeer.FromElement(this) as SecretFieldPeer)?.StateChanged();
}
