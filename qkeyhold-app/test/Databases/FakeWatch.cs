using QKeyhold.Core.Util.Os;

namespace QKeyhold.App.Tests.Databases;

/// <summary>A system that tells what the test says. Nothing of the computer is locked or sleeps.</summary>
internal sealed class FakeWatch : IDesktopWatch
{
    private Action<DesktopChange, Action>? _told;
    private Action<DesktopChange, string?>? _missing;
    private int _answered;

    /// <summary>How many changes were answered.</summary>
    internal int Answered => Volatile.Read(ref _answered);

    /// <summary>Runs with each answer, on the thread that gives it.</summary>
    internal Action? Answering { get; set; }

    internal bool IsFollowed => _told is not null;

    public IDisposable Start(
        Action<DesktopChange, Action> told,
        Action<DesktopChange, string?> missing
    )
    {
        (_told, _missing) = (told, missing);
        return new End(this);
    }

    internal void Tell(DesktopChange change) => _told?.Invoke(change, () =>
        {
            Answering?.Invoke();
            Interlocked.Increment(ref _answered);
        });

    internal void Miss(DesktopChange change, string? why = "mock reason") =>
        _missing?.Invoke(change, why);

    private sealed class End(FakeWatch watch) : IDisposable
    {
        public void Dispose() => watch._told = null;
    }
}
