namespace QKeyhold.Core.Databases;

/// <summary>
/// The recovery files a session offers to the user. Its end gives them back, so that the next unlock finds
/// them. Callable from any thread.
/// </summary>
internal sealed class SessionOffers : IDisposable
{
    private readonly Lock _gate = new();
    private readonly List<UnsavedVersion> _versions = [];
    private bool _isDisposed;

    /// <summary>Notes versions that go to the caller of the session.</summary>
    /// <param name="versions">The versions.</param>
    /// <returns>False after the end.</returns>
    internal bool TryAdd(IReadOnlyList<UnsavedVersion> versions)
    {
        lock (_gate)
        {
            // Those the user has decided on.
            _versions.RemoveAll(version => version.Slot is null);
            if (!_isDisposed)
            {
                _versions.AddRange(versions.Where(version => version.Slot is not null));
            }
            return !_isDisposed;
        }
    }

    /// <summary>Gives back what is still offered. It asks the drive.</summary>
    public void Dispose()
    {
        List<UnsavedVersion> left;
        lock (_gate)
        {
            _isDisposed = true;
            left = [.. _versions];
            _versions.Clear();
        }
        left.ForEach(version => version.Dispose());
    }
}
