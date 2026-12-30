using Microsoft.Extensions.Logging;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// Watches the folder of a file, because programs save by a rename. It reports too much rather than too
/// little. The events of the system only set a mark: the caller waits for it on a task of its own.
/// </summary>
/// <remarks>
/// A link is followed once, at the start, and the watch stays with a folder that is moved:
/// <see cref="IsInPlace"/> tells. A drive on the network can report nothing at all, and neither Linux nor
/// macOS says that a drive is gone.
/// </remarks>
internal sealed class LocalWatch : IDatabaseWatch
{
    /// <summary>The rest after a change that ends a burst: a program writes a file in many parts.</summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(500);

    /// <summary>The longest burst, so that a file written all the time is reported too.</summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);

    private readonly FileSystemWatcher _watcher;
    private readonly OsTraits _os;
    private readonly string _path;

    /// <summary>Where the path led at the start.</summary>
    private readonly string _target;

    /// <summary>The name as the system stores it, which its events have.</summary>
    private readonly string _name;
    private readonly string? _folderId;
    private readonly ILogger _log;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();

    /// <summary>Completed by an event; a new one follows with each report.</summary>
    private TaskCompletionSource _event = New();
    private bool _isEnded;

    private LocalWatch(string path, string target, OsTraits os, ILogger log, TimeProvider clock)
    {
        (_path, _target, _os, _log, _clock) = (path, target, os, log, clock);
        _name = Path.GetFileName(os.RealPath(target));
        var folder = Path.GetDirectoryName(target)!;
        _folderId = os.FolderId(folder);
#pragma warning disable CA2000 // This object disposes it.
        // Without the name: the system would read it as a pattern.
        var watcher = new FileSystemWatcher(folder);
#pragma warning restore CA2000
        _watcher = watcher;
        watcher.NotifyFilter =
            NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
        watcher.Changed += (_, e) => Mark(e.Name);
        watcher.Created += (_, e) => Mark(e.Name);
        watcher.Deleted += (_, e) => Mark(e.Name);
        watcher.Renamed += (_, e) => Mark(e.OldName, e.Name);
        watcher.Error += (_, e) => Fail(e.GetException());
    }

    /// <summary>Starts to watch.</summary>
    /// <param name="path">The full path of the file; it need not exist.</param>
    /// <param name="os">Tells names and folders apart.</param>
    /// <param name="log">Learns of a failure, without a path.</param>
    /// <param name="clock">Measures the rest after a change.</param>
    /// <param name="enable">Takes the place of the start by the system, for a test.</param>
    /// <returns>Null when the system cannot.</returns>
    internal static LocalWatch? Start(
        string path,
        OsTraits os,
        ILogger log,
        TimeProvider clock,
        Action<FileSystemWatcher>? enable = null
    )
    {
        LocalWatch? watch = null;
        try
        {
            watch = new LocalWatch(path, SafePath.FollowLinks(path), os, log, clock);
            (enable ?? (watcher => watcher.EnableRaisingEvents = true))(watch._watcher);
            return watch;
        }
        catch (Exception e)
            when (e
                    is IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or PlatformNotSupportedException
            )
        {
            // No such folder, or the system has no watch left.
            log.LogWarning("A database is not watched: {Reason}", e.GetType().Name);
            watch?.Dispose();
            return null;
        }
    }

    /// <inheritdoc/>
    public async Task<bool> NextAsync(CancellationToken cancel)
    {
        var next = Current();
        await next.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            return await RestAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The change was not reported yet, so the next call does.
            Mark();
            throw;
        }
    }

    /// <inheritdoc/>
    public bool IsInPlace()
    {
        try
        {
            return SafePath.FollowLinks(_path) == _target
                && _os.FolderId(Path.GetDirectoryName(_target)!) == _folderId;
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The path leads nowhere now.
            return false;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        End();
        _watcher.Dispose();
    }

    /// <summary>Waits until nothing changes, or for as long as a burst may take.</summary>
    /// <returns>False after the end.</returns>
    private async Task<bool> RestAsync(CancellationToken cancel)
    {
        var start = _clock.GetTimestamp();
        while (_clock.GetElapsedTime(start) < Longest)
        {
            var next = Renew();
            if (next is null)
            {
                return false;
            }
            var rest = Task.Delay(Quiet, _clock, cancel);
            if (await Task.WhenAny(next, rest).ConfigureAwait(false) == rest)
            {
                await rest.ConfigureAwait(false);
                break;
            }
        }
        return true;
    }

    private Task Current()
    {
        lock (_gate)
        {
            return _event.Task;
        }
    }

    /// <summary>Waits for what follows from here on; null after the end.</summary>
    private Task? Renew()
    {
        lock (_gate)
        {
            if (_isEnded)
            {
                return null;
            }
            if (_event.Task.IsCompleted)
            {
                _event = New();
            }
            return _event.Task;
        }
    }

    /// <summary>
    /// Sets the mark for an event of the file, in any case of its name and by the name in the path too. An
    /// event can come without a name.
    /// </summary>
    internal void Mark(params ReadOnlySpan<string?> names)
    {
        foreach (var name in names)
        {
            if (
                name is null
                || name.Equals(_name, StringComparison.OrdinalIgnoreCase)
                || name.Equals(Path.GetFileName(_target), StringComparison.OrdinalIgnoreCase)
            )
            {
                Mark();
            }
        }
    }

    private void Mark()
    {
        lock (_gate)
        {
            _event.TrySetResult();
        }
    }

    /// <summary>Takes a failure of the system, which can end the watch.</summary>
    internal void Fail(Exception failure)
    {
        if (failure is InternalBufferOverflowException)
        {
            // Events were lost, and the watch goes on.
            Mark();
            return;
        }
        _log.LogWarning("The watch of a database ended: {Reason}", failure.GetType().Name);
        End();
    }

    private void End()
    {
        lock (_gate)
        {
            _isEnded = true;
            _event.TrySetResult();
        }
    }

    private static TaskCompletionSource New() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
