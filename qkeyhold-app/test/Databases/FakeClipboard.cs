using QKeyhold.App.View;
using QKeyhold.Core.Security;

namespace QKeyhold.App.Tests.Databases;

/// <summary>A clipboard of the test alone. Another program can use it too.</summary>
internal sealed class FakeClipboard : ISecretClipboard
{
    private SecretText? _value;
    private Action? _waits;

    /// <summary>The copy of the system itself, as Windows has after a paste and macOS from the copy on.</summary>
    private string? _left;
    private bool _mayHold;

    /// <summary>What another program would paste.</summary>
    internal string Text => Foreign ?? _left ?? (_value is { } value ? value.Span.ToString() : "");

    /// <summary>Whether the system makes a copy of its own.</summary>
    internal bool KeepsText { get; set; }

    /// <summary>What another program has copied, or null.</summary>
    internal string? Foreign { get; private set; }

    internal int Cleared { get; private set; }

    internal bool Fails { get; set; }

    /// <summary>Whether the system answers only at <see cref="Answer"/>.</summary>
    internal bool IsSlow { get; set; }

    public void Put(SecretText value, Action<bool> done)
    {
        _value?.Dispose();
        _value = null;
        if (Fails)
        {
            value.Dispose();
            done(false);
            return;
        }
        (_value, Foreign, _mayHold) = (value, null, true);
        _left = KeepsText ? value.Span.ToString() : null;
        Reply(() => done(_value == value));
    }

    public void Clear(Action<bool> done)
    {
        if (!_mayHold)
        {
            done(true);
            return;
        }
        Cleared++;
        _value?.Dispose();
        _value = null;
        if (!Fails)
        {
            (_left, _mayHold) = (null, false);
        }
        Reply(() => done(!Fails));
    }

    internal void CopyElsewhere(string text) => Foreign = text;

    /// <summary>Lets the system answer what it was asked.</summary>
    internal void Answer()
    {
        var waits = _waits;
        _waits = null;
        waits?.Invoke();
    }

    private void Reply(Action done)
    {
        if (IsSlow)
        {
            _waits += done;
        }
        else
        {
            done();
        }
    }
}
