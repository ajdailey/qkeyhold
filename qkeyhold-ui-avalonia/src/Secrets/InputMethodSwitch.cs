using Avalonia.Input;
using Avalonia.Input.TextInput;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Gives the system's input method to a field, or turns it off. The toolkit turns it off only when
/// a client goes away, so a field that is the first with the focus gives one and takes it back at
/// once. No key comes in between.
/// </summary>
internal sealed class InputMethodSwitch
{
    private readonly InputElement _field;
    private readonly SecretWindow _window;
    private readonly TextInputMethodClient _client;
    private readonly bool _keep;
    private bool _giving;
    private bool _typing;

    /// <summary>Follows a field.</summary>
    /// <param name="field">The field.</param>
    /// <param name="window">Its focus and window.</param>
    /// <param name="client">The client to give.</param>
    /// <param name="keep">False to turn the input method off.</param>
    internal InputMethodSwitch(
        InputElement field,
        SecretWindow window,
        TextInputMethodClient client,
        bool keep
    )
    {
        (_field, _window, _client, _keep) = (field, window, client, keep);
        field.TextInputMethodClientRequested += Give;
        if (!keep)
        {
            window.Changed += Follow;
        }
    }

    private void Give(object? sender, TextInputMethodClientRequestedEventArgs request)
    {
        // The request of a button inside the field comes past here too.
        if (_keep || _giving)
        {
            request.Client = _field.IsFocused ? _client : null;
            return;
        }
        _giving = true;
        try
        {
            // The toolkit asks a second time inside this call, gets the client and passes it on.
            // The first request then ends without one, which turns the input method off.
            AskAgain();
        }
        finally
        {
            _giving = false;
        }
    }

    /// <summary>
    /// Windows and X11 connect the input method with a window when it becomes active, which can be
    /// after the field got the focus.
    /// </summary>
    private void Follow()
    {
        var typing = _window.IsTyping;
        if (typing && !_typing)
        {
            AskAgain();
            // X11 marks its window as active only after it has told the toolkit.
            SecretLater.Run(() =>
            {
                if (_window.IsTyping)
                {
                    AskAgain();
                }
            });
        }
        _typing = typing;
    }

    private void AskAgain() =>
        _field.RaiseEvent(
            new TextInputMethodClientRequeryRequestedEventArgs
            {
                RoutedEvent = InputMethod.TextInputMethodClientRequeryRequestedEvent,
            }
        );
}
