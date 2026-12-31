using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>Collects the arrays the code under test keeps secrets in, until it is disposed.</summary>
internal sealed class SecretBuffers : IDisposable
{
    private readonly List<char[]> _all = [];

    internal SecretBuffers() => SecretBuffer.Created = _all.Add;

    /// <summary>The number of arrays.</summary>
    internal int Count => _all.Count;

    public void Dispose() => SecretBuffer.Created = null;

    /// <summary>Checks that an array was used and that each is zero.</summary>
    internal void CheckCleared()
    {
        Assert.NotEmpty(_all);
        Assert.All(_all, text => Assert.False(text.AsSpan().ContainsAnyExcept('\0')));
    }

    /// <summary>Checks that no more than some arrays hold a text.</summary>
    internal void CheckNotHolding(string text, int except) =>
        Assert.InRange(Holding(text), 0, except);

    /// <summary>The length of the largest array.</summary>
    internal int Largest => _all.Max(text => text.Length);

    /// <summary>Counts the arrays that hold a text.</summary>
    internal int Holding(string text) =>
        _all.Count(each => each.AsSpan().IndexOf(text, StringComparison.Ordinal) >= 0);
}
