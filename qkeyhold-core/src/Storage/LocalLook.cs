using QKeyhold.Core.IO;

namespace QKeyhold.Core.Storage;

/// <summary>
/// Looks at the date and the size of a file at an interval, where a watched folder would hold its drive.
/// It reads no content, and nothing stays open between two looks.
/// </summary>
/// <remarks>
/// <para>
/// A change that keeps date and size is missed, as is one that was undone before the next look. A save
/// compares the content anyway.
/// </para>
/// <para>
/// A look can hang on a network drive that went away. There is only one at a time, nothing waits for it
/// after a cancel or the end, and no other starts until it is back.
/// </para>
/// </remarks>
internal sealed class LocalLook : IDatabaseWatch
{
    /// <summary>The time between two looks.</summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    private readonly Func<FileLook> _read;
    private readonly TimeProvider _clock;

    /// <summary>Not disposed: the pool can still run what waits for it.</summary>
    private readonly CancellationTokenSource _ending = new();
    private readonly CancellationToken _ended;

    /// <summary>The look that is due or running, also after the caller has stopped waiting for it.</summary>
    private Task<FileLook>? _look;

    /// <summary>What the caller knows of, or null before the first look.</summary>
    private FileLook? _reported;

    /// <summary>Starts nothing yet: the first look belongs to the first wait.</summary>
    /// <param name="path">The full path of the file; it need not exist.</param>
    /// <param name="clock">Tells when to look.</param>
    /// <param name="read">Looks in the place of the drive, for a test.</param>
    internal LocalLook(string path, TimeProvider clock, Func<FileLook>? read = null)
    {
        (_read, _clock, _ended) = (read ?? (() => FileLook.At(path)), clock, _ending.Token);
    }

    /// <inheritdoc/>
    /// <remarks>Each look follows the path anew.</remarks>
    public bool IsInPlace() => true;

    /// <inheritdoc/>
    /// <remarks>
    /// The first call returns after the first look, so that the caller compares what happened before it.
    /// </remarks>
    public async Task<bool> NextAsync(CancellationToken cancel)
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancel, _ended);
        try
        {
            if (_reported is null)
            {
                _reported = await LookAsync(TimeSpan.Zero, ends.Token).ConfigureAwait(false);
                return true;
            }
            FileLook found;
            do
            {
                found = await LookAsync(Interval, ends.Token).ConfigureAwait(false);
                if (found != _reported)
                {
                    found = await RestAsync(found, ends.Token).ConfigureAwait(false);
                }
            } while (found == _reported);
            _reported = found;
            return true;
        }
        catch (OperationCanceledException) when (_ended.IsCancellationRequested)
        {
            // The result says so.
            return false;
        }
    }

    /// <inheritdoc/>
    /// <remarks>What waits can be code of the caller, which does not run in here.</remarks>
    public void Dispose() => _ = _ending.CancelAsync();

    /// <summary>Looks more often until two looks are the same, or for as long as a burst may take.</summary>
    private async Task<FileLook> RestAsync(FileLook found, CancellationToken cancel)
    {
        var start = _clock.GetTimestamp();
        while (_clock.GetElapsedTime(start) < LocalWatch.Longest)
        {
            var next = await LookAsync(LocalWatch.Quiet, cancel).ConfigureAwait(false);
            if (next == found)
            {
                break;
            }
            found = next;
        }
        return found;
    }

    /// <summary>Waits for the look that is under way, or for a new one.</summary>
    private async Task<FileLook> LookAsync(TimeSpan delay, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        _look ??= ReadAsync(delay);
        var found = await _look.WaitAsync(cancel).ConfigureAwait(false);
        _look = null;
        return found;
    }

    private async Task<FileLook> ReadAsync(TimeSpan delay)
    {
        // Always on another thread, which the drive can hold up.
        await Task.Delay(delay, _clock, _ended).ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        return _read();
    }
}

/// <summary>What a look at a file finds.</summary>
/// <param name="HasFolder">False when its folder cannot be reached, as without its drive.</param>
/// <param name="Length">The size, or null when there is no file.</param>
/// <param name="Written">The date of the last change, in UTC; the least one without a file.</param>
internal sealed record FileLook(bool HasFolder, long? Length, DateTime Written)
{
    private static readonly FileLook _away = new(false, null, default);

    /// <summary>Looks at a file. A link is followed anew each time, as a save does.</summary>
    /// <param name="path">The full path.</param>
    internal static FileLook At(string path)
    {
        try
        {
            var file = new FileInfo(SafePath.FollowLinks(path));
            return file.Exists
                ? new FileLook(true, file.Length, file.LastWriteTimeUtc)
                : _away with
                {
                    HasFolder = file.Directory!.Exists,
                };
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The drive went away during the look, or the account may not ask.
            return _away;
        }
    }
}
