using Microsoft.Extensions.Logging;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// The place of one recovery file, which nobody else touches until it is disposed. The dispose leaves the
/// file: only <see cref="Remove"/> deletes it.
/// </summary>
/// <remarks>
/// The lock can lose its effect: its file is deleted, the drive comes back as another one, or the file
/// system has no locks. So each question for the file is answered by the drive, not from memory.
/// </remarks>
public sealed class RecoverySlot : IDisposable
{
    /// <summary>FAT stores even seconds.</summary>
    private static readonly TimeSpan _rounding = TimeSpan.FromSeconds(2);

    private readonly RecoveryFolder _folder;
    private readonly string _path;
    private readonly string _lockPath;
    private readonly IDisposable _lock;
    private readonly OsTraits _os;
    private readonly ILogger _log;

    /// <summary>The lock file at the start.</summary>
    private readonly string? _lockId;

    /// <summary>The file as this object wrote or read it last, or null.</summary>
    private FileMark? _mark;
    private int _isDisposed;

    /// <param name="folder">Makes another place.</param>
    /// <param name="paths">The file and its lock.</param>
    /// <param name="held">The open lock file; this object disposes it.</param>
    /// <param name="os">Works with the files.</param>
    /// <param name="log">Receives what could not be done, without a path.</param>
    internal RecoverySlot(
        RecoveryFolder folder,
        (string File, string Lock) paths,
        IDisposable held,
        OsTraits os,
        ILogger log
    )
    {
        (_folder, (_path, _lockPath), _lock) = (folder, paths, held);
        (_os, _log) = (os, log);
        _lockId = os.FileId(_lockPath);
    }

    /// <summary>The session that has the file or offers it; null for a moment at the start.</summary>
    internal RecoveryOwner? Owner { get; set; }

    /// <summary>When the file was written last, in UTC, as the drive says; the least time without one.</summary>
    internal DateTime Written => _mark?.Written ?? default;

    /// <summary>Whether there is a file.</summary>
    internal bool HasFile => TemporaryFile.IsThere(_path);

    /// <summary>Whether the lock that this object holds is still the one that others would ask for.</summary>
    internal bool IsOwned =>
        _os.FileId(_lockPath) is { } now && (now == _lockId || now.Length == 0 || _lockId is "");

    /// <summary>Whether the file that was read or written last is still in its place and owned.</summary>
    internal bool IsInPlace => _mark is not null && IsSame(Mark()) && IsOwned;

    /// <summary>
    /// Whether a write may replace what is there: nothing, or the file that was read or written last.
    /// </summary>
    internal bool CanReplace => IsOwned && (Mark() is not { } now || IsSame(now));

    /// <summary>Tells whether a path leads to this file.</summary>
    /// <param name="path">A full path; links are followed.</param>
    /// <returns>Null when the drive cannot tell.</returns>
    /// <exception cref="IOException">The path has a circle of links.</exception>
    internal bool? IsAt(string path) => LocalTarget.IsSameFile(path, _path, _os);

    /// <summary>Opens the file to look at its start.</summary>
    /// <returns>The receiver disposes it.</returns>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not read it.</exception>
    internal FileStream OpenStart() => _os.OpenExisting(_path, FileAccess.Read, _os.Reader);

    /// <summary>Reads the file.</summary>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>The receiver disposes it.</returns>
    /// <inheritdoc cref="SteadyFile.ReadAsync(CancellationToken)" path="/exception"/>
    internal async Task<SteadyContent> ReadAsync(CancellationToken cancel)
    {
        var file = new SteadyFile(_path, LocalStore.Longest, _os);
        var content = await file.ReadAsync(cancel).ConfigureAwait(false);
        var mark = Mark();
        // Replaced since, it is not the one that was read.
        _mark = file.IsUnchanged(content) ? mark : null;
        return content;
    }

    /// <summary>Replaces the file as a whole, or leaves it as it was.</summary>
    /// <param name="write">Writes the encrypted database; what it throws passes through.</param>
    /// <param name="cancel">Ends the work until the new file has the name.</param>
    /// <returns>
    /// The place with the content: another one when a program holds the old file or has replaced it. The
    /// caller disposes it too.
    /// </returns>
    /// <exception cref="IOException">It cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    internal RecoverySlot Write(Action<Stream> write, CancellationToken cancel)
    {
        var place = this;
        AtomicFile.Write(
            _path,
            write,
            // The content took a while, and a drive without locks lets others write meanwhile.
            () => CanReplace,
            part => (place = Rescue(part)) is not null,
            _os,
            cancel
        );
        place!._mark = place.Mark();
        place.Flush();
        return place;
    }

    /// <summary>
    /// Deletes the file if it is the one that was read or written last. One that somebody else put there can
    /// have other edits.
    /// </summary>
    /// <returns>
    /// Whether it is known to be gone. False also when the drive is away: without its lock file nothing says
    /// that the folder was asked.
    /// </returns>
    /// <exception cref="IOException">It stays.</exception>
    /// <exception cref="UnauthorizedAccessException">It stays.</exception>
    internal bool Remove()
    {
        var wasThere = IsOwned;
        if (Mark() is { } now)
        {
            if (!IsSame(now))
            {
                return false;
            }
            _os.DeleteFile(_path, OsTraits.Patience);
        }
        else if (!wasThere || !IsOwned)
        {
            return false;
        }
        _mark = null;
        Flush();
        return true;
    }

    /// <summary>Ends the ownership. Callable more than once, on any thread.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }
        // While it is held, no other session can put a file there.
        var isNeedless = !HasFile && IsOwned;
        _lock.Dispose();
        try
        {
            if (isNeedless)
            {
                _os.DeleteFile(_lockPath, TimeSpan.Zero);
            }
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // A later look for files of ended sessions deletes it.
            _log.LogWarning("A lock file stays: {Reason}", e.GetType().Name);
        }
        finally
        {
            RecoveryFolder.Release(_lockPath);
        }
    }

    /// <summary>Gives a whole new file a place of its own; null when that fails too.</summary>
    private RecoverySlot? Rescue(string part)
    {
        RecoverySlot? other = null;
        try
        {
            other = _folder.Claim();
            other.Owner = Owner;
            _os.MoveFile(part, other._path, OsTraits.Patience);
            return other;
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The caller hears of the first failure.
            _log.LogWarning("A recovery file gets no other name: {Reason}", e.GetType().Name);
            other?.Dispose();
            return null;
        }
    }

    /// <summary>
    /// Whether a file is the one that was read or written last: the same number and length, and nearly the
    /// same time, as some drives round it later. A drive without numbers leaves length and time.
    /// </summary>
    private bool IsSame(FileMark? now) =>
        (now, _mark) is ({ } one, { } two)
        && (one.Id, one.Length) == (two.Id, two.Length)
        && (one.Written - two.Written).Duration() <= _rounding;

    /// <summary>What the drive says about the file now; null when there is none, or nothing is known.</summary>
    private FileMark? Mark()
    {
        try
        {
            var file = new FileInfo(_path);
            return file.Exists
                ? new FileMark(_os.FileId(_path), file.Length, file.LastWriteTimeUtc)
                : null;
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // It went away during the question.
            return null;
        }
    }

    /// <summary>A power failure could bring back the name of before.</summary>
    private void Flush()
    {
        try
        {
            _os.FlushFolder(Path.GetDirectoryName(_path)!);
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The file itself is flushed.
            _log.LogWarning("The recovery folder was not flushed: {Reason}", e.GetType().Name);
        }
    }

    /// <summary>Tells one file, and one state of it, from another without reading it.</summary>
    private sealed record FileMark(string? Id, long Length, DateTime Written);
}
