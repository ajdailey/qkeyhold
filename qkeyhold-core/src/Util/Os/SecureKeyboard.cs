namespace QKeyhold.Core.Util.Os;

/// <summary>
/// Keeps typed keys from other programs while a field for a secret needs it, where the system can.
/// It does nothing before <see cref="Start"/>, so tests do not change the keyboard of the system.
/// Used on the UI thread only.
/// </summary>
/// <param name="input">The system's switch.</param>
public sealed class SecureKeyboard(ISecureInput input)
{
    private readonly HashSet<object> _fields = new(ReferenceEqualityComparer.Instance);
    private Action<string>? _failed;
    private bool _on;
    private bool _told;

    /// <summary>
    /// Lets the fields turn it on. The program calls this once, before its first window, and keeps
    /// the result in a <c>using</c> around its UI loop. The application takes it, so that it cannot
    /// be made without it.
    /// </summary>
    /// <param name="failed">Takes the reason of the first failure; later ones are not told.</param>
    /// <exception cref="InvalidOperationException">It was started and has not ended.</exception>
    public SecureKeyboardUse Start(Action<string> failed)
    {
        if (_failed is not null)
        {
            throw new InvalidOperationException("Started twice");
        }
        _failed = failed;
        Apply();
        return new SecureKeyboardUse(this);
    }

    /// <summary>Tells whether a field needs it. It is on while at least one does.</summary>
    /// <param name="field">The field.</param>
    /// <param name="needed">True while the user can type into the field.</param>
    public void Set(object field, bool needed)
    {
        if (needed)
        {
            _fields.Add(field);
        }
        else
        {
            _fields.Remove(field);
        }
        Apply();
    }

    /// <summary>
    /// A field cannot tell when it needs it. Where the system has the switch, this counts as a
    /// failure.
    /// </summary>
    /// <param name="reason">Why, without a secret.</param>
    public void Miss(string reason)
    {
        if (input.Exists)
        {
            Tell(reason);
        }
    }

    /// <summary>Turns it off for good.</summary>
    internal void Stop()
    {
        _fields.Clear();
        Apply();
        _failed = null;
    }

    /// <summary>
    /// Makes one call for each change, so the system's count is 0 or 1. After a failure the next
    /// change tries again.
    /// </summary>
    private void Apply()
    {
        var needed = _fields.Count > 0;
        if (_failed is null || needed == _on)
        {
            return;
        }
        string? reason = null;
        try
        {
            var status = needed ? input.Enable() : input.Disable();
            reason = status == 0 ? null : $"status {status}";
        }
        catch (Exception e)
        {
            // Told below. The user can type without it.
            reason = e.GetType().Name;
        }
        if (reason is null)
        {
            _on = needed;
        }
        else
        {
            Tell(reason);
        }
    }

    private void Tell(string reason)
    {
        if (!_told && _failed is not null)
        {
            _told = true;
            _failed(reason);
        }
    }
}

/// <summary>
/// Proof that <see cref="SecureKeyboard.Start"/> was called. Its end turns the switch off, also
/// after a failure of the program.
/// </summary>
public sealed class SecureKeyboardUse : IDisposable
{
    private readonly SecureKeyboard _keyboard;

    internal SecureKeyboardUse(SecureKeyboard keyboard) => _keyboard = keyboard;

    /// <summary>Turns the switch off for good.</summary>
    public void Dispose() => _keyboard.Stop();
}
