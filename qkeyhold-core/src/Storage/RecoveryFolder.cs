using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.Config;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Storage;

/// <summary>
/// The recovery files: encrypted databases with edits that are not saved, for each session its own. It sees
/// encrypted bytes only, and the names are random.
/// </summary>
/// <remarks>
/// A session holds a lock file for as long as it lives, in any process. The system ends the lock with the
/// process, so a file whose lock can be taken belongs to no session. Within the process a set of them says
/// so, also on a file system without locks.
/// </remarks>
/// <param name="settings">Where they are and when they are written.</param>
/// <param name="os">Creates folder and files for this account only.</param>
/// <param name="log">Receives what could not be done, without a path.</param>
public sealed partial class RecoveryFolder(RecoverySettings settings, OsTraits os, ILogger log)
{
    private const string Database = ".kdbx";
    private const string LockFile = ".lock";

    /// <summary>
    /// The lock files that sessions of this process have, with their places; null for a moment at the start.
    /// </summary>
    private static readonly ConcurrentDictionary<string, RecoverySlot?> _own = new();

    /// <summary>The turns, by the path of the folder. They stay, as anybody can wait for one.</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _turns = new();

    /// <summary>Where they are and when they are written.</summary>
    internal RecoverySettings Settings { get; } = settings;

    /// <summary>Tells when to write and how old a file is; a test decides that itself.</summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>
    /// The turn to look through the files, one for each folder in the process. Two looks at once would find
    /// files held by each other.
    /// </summary>
    internal SemaphoreSlim Turn => _turns.GetOrAdd(Settings.Folder, _ => new(1, 1));

    /// <summary>Whether a write failed for want of space.</summary>
    /// <param name="failure">What it threw.</param>
    internal bool IsDiskFull(Exception failure) => os.IsDiskFull(failure);

    /// <summary>
    /// Makes a place for a file of a session. It creates the folder. In portable mode it writes nothing while
    /// the stick is away, which can leave its mount point on the computer.
    /// </summary>
    /// <returns>The session disposes it.</returns>
    /// <exception cref="IOException">There is none.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    internal RecoverySlot Claim()
    {
        if (IsAway())
        {
            throw new DirectoryNotFoundException("The portable program is away.");
        }
        os.CreateOwnerOnlyFolder(Settings.Folder);
        try
        {
            os.MakeOwnerOnly(Settings.Folder);
            os.FlushFolder(Path.GetDirectoryName(Settings.Folder)!);
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // The files in it are for the account only in any case.
            log.LogWarning("The recovery folder stays as it is: {Reason}", e.GetType().Name);
        }
        return Hold(RandomNumberGenerator.GetHexString(32, lowercase: true), FileMode.CreateNew);
    }

    /// <summary>
    /// Lists the files that no session of this process has, and deletes what killed processes left without
    /// content. Nothing is locked: the next step can find a file held or gone.
    /// </summary>
    public RecoveryOrphans FindOrphans()
    {
        var files = new List<RecoveryOrphan>();
        var held = new List<RecoveryOrphan>();
        try
        {
            if (!IsThere())
            {
                return new([], IsReadable: true);
            }
            var folder = new DirectoryInfo(Settings.Folder);
            var limit = Clock.GetUtcNow().UtcDateTime - TemporaryFile.Abandoned;
            // One listing for all: the folder can hold thousands.
            foreach (
                var group in folder
                    .EnumerateFiles()
                    .Where(file => OwnName().IsMatch(file.Name))
                    .GroupBy(file => file.Name[..32])
                    .ToList()
            )
            {
                var file = group.FirstOrDefault(each => each.Name == group.Key + Database);
                var orphan = new RecoveryOrphan(
                    group.Key,
                    file?.LastWriteTimeUtc ?? default,
                    [
                        .. group
                            .Select(each => each.Name)
                            .Where(name => name.EndsWith(".tmp", StringComparison.Ordinal)),
                    ]
                );
                if (file is { LinkTarget: null, Exists: true, Length: > 0 })
                {
                    (IsHeld(orphan, out _) ? held : files).Add(orphan);
                }
                // A session that starts makes its lock first, so without a file only the age tells.
                else if (file is null && group.All(each => each.LastWriteTimeUtc < limit))
                {
                    Take(orphan, out _)?.Dispose();
                }
            }
            return new([.. files.OrderByDescending(each => each.Written)], IsReadable: true)
            {
                Held = held,
            };
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            log.LogWarning("The recovery folder cannot be read: {Reason}", e.GetType().Name);
            return new(files, IsReadable: false);
        }
    }

    /// <summary>Tells whether there is a folder; before the first edit there is none.</summary>
    /// <exception cref="IOException">Nobody can tell, or something else has the name.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not ask.</exception>
    private bool IsThere()
    {
        try
        {
            if (!File.GetAttributes(Settings.Folder).HasFlag(FileAttributes.Directory))
            {
                throw new IOException("The recovery folder is a file.");
            }
        }
        catch (Exception e) when (OsTraits.IsMissing(e) && !IsAway())
        {
            // The usual state before the first edit.
            return false;
        }
        return true;
    }

    /// <summary>
    /// Whether the stick of a portable program is away. Its marker tells that, as a stick can come back with
    /// another number, and an empty mount point has no marker.
    /// </summary>
    private bool IsAway() =>
        Settings.PortableFolder is { } program
        && !File.Exists(Path.Combine(program, SettingsLocation.PortableMarker));

    /// <summary>Tells whether a session of this process has a file now.</summary>
    /// <param name="file">The file.</param>
    /// <param name="holder">Its place, only to look at. Null while it is being taken.</param>
    internal bool IsHeld(RecoveryOrphan file, out RecoverySlot? holder) =>
        _own.TryGetValue(PathOf(file.Id, LockFile), out holder);

    /// <summary>Opens a file that a session of another process can have, to look at its start.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The receiver disposes it.</returns>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not read it.</exception>
    internal FileStream OpenStart(RecoveryOrphan file) =>
        os.OpenExisting(PathOf(file.Id, Database), FileAccess.Read, os.Reader);

    /// <summary>Takes the file of an ended session.</summary>
    /// <param name="orphan">The file.</param>
    /// <param name="reason">Why there is no result; null when the file is gone.</param>
    /// <returns>The caller disposes it. Null when it cannot be had.</returns>
    internal RecoverySlot? Take(RecoveryOrphan orphan, out SkipReason? reason)
    {
        reason = null;
        RecoverySlot? slot = null;
        try
        {
            slot = Hold(orphan.Id, FileMode.OpenOrCreate);
            foreach (var part in orphan.Parts)
            {
                RemovePart(part);
            }
            // The session can have removed its file before the lock was free, and its lock file with it.
            if (slot is { HasFile: true, IsOwned: true })
            {
                var result = slot;
                slot = null;
                return result;
            }
            reason = slot.HasFile ? SkipReason.InUse : null;
            return null;
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            reason = ReasonOf(e);
            if (reason != SkipReason.InUse)
            {
                log.LogWarning("A recovery file cannot be taken: {Reason}", e.GetType().Name);
            }
            return null;
        }
        finally
        {
            slot?.Dispose();
        }
    }

    /// <summary>Why a file could not be opened or locked.</summary>
    /// <param name="failure">What was thrown.</param>
    internal SkipReason ReasonOf(Exception failure) =>
        failure is UnauthorizedAccessException ? SkipReason.NoAccess
        : CanPass(failure) ? SkipReason.InUse
        : SkipReason.Unreadable;

    /// <summary>
    /// Whether another try can succeed. On Windows that includes a refused access, which a file gives while
    /// it is being deleted.
    /// </summary>
    /// <param name="failure">What was thrown.</param>
    internal bool CanPass(Exception failure) =>
        failure is FileBusyException || os.CanBeHeld(failure);

    /// <summary>Lets the sessions of this process have a lock file again.</summary>
    internal static void Release(string lockPath) => _own.TryRemove(lockPath, out _);

    private RecoverySlot Hold(string id, FileMode mode)
    {
        var (path, lockPath) = (PathOf(id, Database), PathOf(id, LockFile));
        if (!_own.TryAdd(lockPath, null))
        {
            throw new FileBusyException();
        }
        try
        {
#pragma warning disable CA2000 // The slot disposes it.
            var held = os.OpenOwnerOnly(
                lockPath,
                new FileStreamOptions
                {
                    Mode = mode,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                }
            );
#pragma warning restore CA2000
            var slot = new RecoverySlot(this, (path, lockPath), held, os, log);
            _own[lockPath] = slot;
            return slot;
        }
        catch
        {
            Release(lockPath);
            throw;
        }
    }

    /// <summary>Deletes what a write left that was killed. Only with the lock.</summary>
    private void RemovePart(string name)
    {
        try
        {
            os.DeleteFile(SafePath.Child(Settings.Folder, name, os), TimeSpan.Zero);
        }
        catch (Exception e) when (LocalTarget.IsOfDrive(e))
        {
            // A program can hold it. That is no reason to hide the file beside it.
            log.LogWarning("A part of a recovery file stays: {Reason}", e.GetType().Name);
        }
    }

    private string PathOf(string id, string end) => SafePath.Child(Settings.Folder, id + end, os);

    [GeneratedRegex(
        @"^[0-9a-f]{32}\.(kdbx|lock|kdbx\.[0-9a-f]{16}\.tmp)\z",
        RegexOptions.NonBacktracking
    )]
    private static partial Regex OwnName();
}
