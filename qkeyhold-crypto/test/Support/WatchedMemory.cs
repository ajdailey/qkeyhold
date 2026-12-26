namespace QKeyhold.Crypto.Tests;

/// <summary>Sees every buffer with key data that the code under test makes.</summary>
internal sealed class WatchedMemory : IDisposable
{
    private readonly List<ulong[]> _made = [];

    /// <summary>Starts to watch.</summary>
    /// <param name="failsAt">The buffer whose making fails, counted from 0; none by default.</param>
    internal WatchedMemory(int failsAt = -1) =>
        SecretWords.Made.Value = words =>
        {
            _made.Add(words);
            if (_made.Count - 1 == failsAt)
            {
                throw new PlannedException();
            }
        };

    internal int Count => _made.Count;

    internal bool HoldsData => _made.Any(words => words.AsSpan().ContainsAnyExcept(0UL));

    internal void AssertCleared(int least)
    {
        Assert.InRange(_made.Count, least, int.MaxValue);
        Assert.All(_made, words => Assert.False(words.AsSpan().ContainsAnyExcept(0UL)));
    }

    /// <summary>Checks all but the buffer whose making failed.</summary>
    internal void AssertClearedBut(int failed)
    {
        Assert.Equal(failed + 1, _made.Count);
        _made.RemoveAt(failed);
        AssertCleared(failed);
    }

    public void Dispose() => SecretWords.Made.Value = null;
}

/// <summary>A failure the test asked for.</summary>
internal sealed class PlannedException : Exception;
