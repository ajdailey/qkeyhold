using QKeyhold.Core.Util.Os;

namespace QKeyhold.Testing;

/// <summary>Counts the calls as the system does and leaves its keyboard alone.</summary>
internal sealed class FakeSecureInput : ISecureInput
{
    /// <summary>The calls of <see cref="Enable"/> not taken back.</summary>
    internal int Count { get; private set; }

    /// <summary>All calls, the failed ones included.</summary>
    internal int Calls { get; private set; }

    /// <summary>Gives the result of a call instead of 0; it can throw.</summary>
    internal Func<int> Result { get; set; } = () => 0;

    public bool Exists { get; init; } = true;

    public int Enable() => Call(1);

    public int Disable() => Call(-1);

    private int Call(int change)
    {
        Calls++;
        var status = Result();
        if (status == 0)
        {
            Count += change;
        }
        return status;
    }
}
