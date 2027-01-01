using QKeyhold.Core.Security;

namespace QKeyhold.App.View;

/// <summary>
/// The system's clipboard for a value of a database. It holds at most one. After a failed
/// <see cref="Put"/> the value before can still be there: call <see cref="Clear"/>. Call on the UI thread, where the
/// answers come too.
/// </summary>
public interface ISecretClipboard
{
    /// <summary>
    /// Puts a value on the clipboard with the marks that keep it out of a history. The value before it is
    /// cleared.
    /// </summary>
    /// <param name="value">The value. This object disposes it, also after a failure.</param>
    /// <param name="done">
    /// Called with true once the value is there, with false after a failure or when <see cref="Clear"/> came first.
    /// </param>
    void Put(SecretText value, Action<bool> done);

    /// <summary>
    /// Takes back every value of this program, one that is still on its way included. What another program has
    /// put on the clipboard since then stays. Until the system has confirmed it, each further call tries again;
    /// after that a call does nothing.
    /// </summary>
    /// <param name="done">Called with false when the system did not let it clear the value.</param>
    void Clear(Action<bool> done);
}
