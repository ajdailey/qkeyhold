using System.Runtime.ExceptionServices;

namespace QKeyhold.Crypto;

/// <summary>
/// Works on the lanes of one step after another. The calling thread takes lanes too, and threads of
/// the pool take what is left. The caller waits only for a helper that is running, never for one the
/// pool has not started, so a full pool costs speed and nothing else. After <see cref="Close"/> no
/// helper works or starts to.
/// </summary>
internal sealed class LaneCrew
{
    private readonly int _lanes;
    private readonly Action<IThreadPoolWorkItem> _start;
    private readonly Helper[] _helpers;

    /// <summary>Guards the fields below.</summary>
    private readonly Lock _gate = new();

    /// <summary>Null once closed: a helper that starts late then keeps no memory alive.</summary>
    private Action<long, int, int>? _work;
    private ExceptionDispatchInfo? _failure;
    private long _step;
    private int _next;

    /// <summary>Creates it; nothing runs yet.</summary>
    /// <param name="lanes">The number of lanes.</param>
    /// <param name="helpers">The most threads besides the caller's.</param>
    /// <param name="work">
    /// Works on a lane. It gets the step, the lane and the number of the worker: 0 is the caller, and no
    /// two threads have one number at a time.
    /// </param>
    /// <param name="start">Starts a helper; the thread pool by default.</param>
    internal LaneCrew(
        int lanes,
        int helpers,
        Action<long, int, int> work,
        Action<IThreadPoolWorkItem>? start = null
    )
    {
        _lanes = lanes;
        _next = lanes;
        _work = work;
        _start = start ?? (item => ThreadPool.UnsafeQueueUserWorkItem(item, preferLocal: false));
        _helpers = [.. Enumerable.Range(1, helpers).Select(number => new Helper(this, number))];
    }

    /// <summary>Works on every lane once. Returns when all are done and no helper is at work.</summary>
    /// <param name="step">Handed to the work.</param>
    /// <param name="alone">Whether the lanes are too short to be worth a helper.</param>
    internal void Run(long step, bool alone)
    {
        lock (_gate)
        {
            (_step, _next) = (step, 0);
        }
        if (!alone)
        {
            foreach (var helper in _helpers)
            {
                helper.Ask();
            }
        }
        Work(0);
        AwaitHelpers();
        lock (_gate)
        {
            _failure?.Throw();
        }
    }

    /// <summary>
    /// Hands out no more lanes and waits for the helpers at work, after a failure in the middle too.
    /// Callable more than once.
    /// </summary>
    internal void Close()
    {
        lock (_gate)
        {
            _work = null;
        }
        AwaitHelpers();
    }

    private void AwaitHelpers()
    {
        foreach (var helper in _helpers)
        {
            helper.AwaitIdle();
        }
    }

    private void Work(int worker)
    {
        while (Take() is (var work, var step, var lane))
        {
            work(step, lane, worker);
        }
    }

    private (Action<long, int, int> Work, long Step, int Lane)? Take()
    {
        lock (_gate)
        {
            return _work is null || _failure is not null || _next >= _lanes
                ? null
                : (_work, _step, _next++);
        }
    }

    private void Fail(Exception failure)
    {
        lock (_gate)
        {
            _failure ??= ExceptionDispatchInfo.Capture(failure);
        }
    }

    private sealed class Helper(LaneCrew crew, int number) : IThreadPoolWorkItem
    {
        /// <summary>Held while the helper works, so taking it waits for the end of its lane.</summary>
        private readonly Lock _busy = new();

        /// <summary>1 while the pool has it and has not started it.</summary>
        private int _asked;

        internal void Ask()
        {
            if (Interlocked.Exchange(ref _asked, 1) == 0)
            {
                crew._start(this);
            }
        }

        internal void AwaitIdle()
        {
            _busy.Enter();
            _busy.Exit();
        }

        public void Execute()
        {
            Volatile.Write(ref _asked, 0);
            // Asked again before its last run has ended: that run takes the lanes.
            if (!_busy.TryEnter())
            {
                return;
            }
            try
            {
                crew.Work(number);
            }
            catch (Exception e)
            {
                // The caller throws it: on this thread it would end the program.
                crew.Fail(e);
            }
            finally
            {
                _busy.Exit();
            }
        }
    }
}
