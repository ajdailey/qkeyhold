using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using QKeyhold.Core.IO;

namespace QKeyhold.Core.Util.Os;

/// <summary>What the system says about an open file.</summary>
/// <param name="Mode">Its kind and mode.</param>
/// <param name="Group">Its group.</param>
/// <param name="Device">With <paramref name="Node"/>, tells it from every other file that exists.</param>
/// <param name="Node">Its number on the device; null when the drive has a new one at each question.</param>
/// <param name="Length">Its bytes.</param>
/// <param name="IsNullDevice">
/// Whether a device is the null device, by its number, which is the same on every Linux and every macOS.
/// </param>
internal readonly record struct UnixStatus(
    int Mode,
    int Group,
    long Device,
    long? Node,
    long Length,
    bool IsNullDevice
);

/// <summary>How a file got a name that nothing had.</summary>
internal enum NewName
{
    /// <summary>It was renamed.</summary>
    Moved,

    /// <summary>It has both names, so the caller deletes the old one.</summary>
    Linked,

    /// <summary>Nothing happened: the drive has neither call.</summary>
    Unsupported,
}

/// <summary>
/// What .NET cannot do with a file on Linux and macOS: open it without waiting for the other end of a
/// pipe, copy its group and access list, rename it without replacing another, and flush a folder.
/// </summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Only the traits of Linux and macOS create these classes."
)]
internal abstract class UnixFile
{
    private const int _kindBits = 0xF000;
    private const int _allModeBits = 0x1FF;
    private const int _ownerBits = 0x1C0;
    private const int _folder = 0x4000;
    private const int _regular = 0x8000;
    private const int _device = 0x2000;

    private const int _writeOnly = 1;
    private const int _readWrite = 2;

    private const int _shared = 1;
    private const int _exclusive = 2;
    private const int _withoutWaiting = 4;
    private const int _unlock = 8;

    /// <summary>The system's numbers for no waiting, no terminal and no inheritance.</summary>
    private protected abstract int OpenFlags { get; }

    /// <summary>The number to open the name only, which needs no right to read.</summary>
    private protected abstract int NameOnly { get; }

    /// <summary>
    /// Opens a file or folder, the only way here: without the numbers above, the open of a pipe waits for
    /// its other end. The receiver disposes the handle.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="more">Further numbers; none for reading.</param>
    private protected SafeFileHandle OpenHandle(string path, int more = 0)
    {
        var name = UnixCalls.Name(path);
        int number;
        while ((number = UnixCalls.OpenFile(name, OpenFlags | more)) < 0)
        {
            var error = Marshal.GetLastPInvokeError();
            if (error != UnixCalls.Interrupted)
            {
                throw UnixCalls.Failure(error);
            }
        }
        return new SafeFileHandle(number, ownsHandle: true);
    }

    /// <summary>Asks about an open file; null after a failure.</summary>
    private protected abstract UnixStatus? StatusOf(int number);

    /// <summary>
    /// Gives an open file the access list of another one. When that has none, a list the new file got from
    /// its folder goes.
    /// </summary>
    /// <returns>False when the file did not get the list and has none.</returns>
    /// <exception cref="IOException">It can have a list the other one does not have.</exception>
    private protected abstract bool CopyList(int source, int target);

    /// <summary>Renames without replacing.</summary>
    /// <returns>Null when this drive or system has no such call.</returns>
    /// <exception cref="IOException">The new name is taken, or the call failed.</exception>
    private protected abstract bool? Rename(byte[] source, byte[] target);

    /// <summary>The path the system has for an existing file or folder, or null.</summary>
    internal abstract string? RealName(string path);

    /// <summary>Opens an existing file as <see cref="OsTraits.OpenExisting"/> says.</summary>
    internal FileStream Open(string path, FileAccess access, FileShare share)
    {
#pragma warning disable CA2000 // The stream owns the handle; a failure disposes it below.
        var handle = OpenHandle(
            path,
            access switch
            {
                FileAccess.Read => 0,
                FileAccess.Write => _writeOnly,
                _ => _readWrite,
            }
        );
#pragma warning restore CA2000
        try
        {
            RequireFile(handle);
            Lock(UnixCalls.Number(handle), share);
            return new LockedFile(handle, access, Unlock);
        }
        catch
        {
            Unlock(handle);
            handle.Dispose();
            throw;
        }
    }

    /// <summary>Checks an open file as <see cref="OsTraits.RequireRegularFile"/> says.</summary>
    /// <exception cref="UnauthorizedAccessException">It is a folder.</exception>
    internal void RequireFile(SafeFileHandle handle)
    {
        var status = Status(handle);
        var kind = status.Mode & _kindBits;
        if (kind == _folder)
        {
            throw UnixCalls.Failure(UnixCalls.IsFolder);
        }
        if (kind != _regular)
        {
            throw new NotAFileException(kind == _device && status.IsNullDevice);
        }
    }

    /// <summary>Gives a file the mode, the group and the access list of another one.</summary>
    /// <remarks>
    /// The bits for the group mean the group of the old file, or the most its access list gives. Without
    /// that group or list, who was a member or named in it would have the rights of all others, which can
    /// be more. So only the account has rights then.
    /// </remarks>
    internal void CopyAccess(string source, string target)
    {
        const FileShare all = FileShare.ReadWrite | FileShare.Delete;
        using var from = Open(source, FileAccess.Read, all);
        // Reading is enough to set rights, and more can be refused: the first copy can take the right to write.
        using var to = Open(target, FileAccess.Read, all);
        var (old, now) = (
            UnixCalls.Number(from.SafeFileHandle),
            UnixCalls.Number(to.SafeFileHandle)
        );
        var (mode, group, _, _, _, _) = Status(old);
        // The group first, or the list would give its rights to another one for a moment. The list in any
        // case: the mode below puts one from the folder into effect.
        var isWhole = group == Status(now).Group || UnixCalls.SetOwner(now, -1, group) == 0;
        isWhole &= CopyList(old, now);
        if (!isWhole)
        {
            // That of the old file would stay in effect for those it names.
            RemoveList(now);
        }
        var wanted = (UnixFileMode)(mode & (isWhole ? _allModeBits : _ownerBits));
        // A drive without modes shows the same for every file and refuses to set one.
        if (File.GetUnixFileMode(to.SafeFileHandle) != wanted)
        {
            File.SetUnixFileMode(to.SafeFileHandle, wanted);
        }
    }

    /// <inheritdoc cref="RemoveList(int)"/>
    internal void RemoveList(SafeFileHandle file) => RemoveList(UnixCalls.Number(file));

    /// <summary>Removes the access list of an open file.</summary>
    /// <exception cref="IOException">It can still have one.</exception>
    private protected abstract void RemoveList(int number);

    /// <summary>
    /// Gives a file a name that nothing has. A look before a rename would leave a gap in which the rename
    /// replaces what another program put there, so the call itself refuses.
    /// </summary>
    internal NewName MoveNew(string source, string target)
    {
        var (from, to) = (UnixCalls.Name(source), UnixCalls.Name(target));
        if (Rename(from, to) is not null)
        {
            return NewName.Moved;
        }
        // A link refuses a name that is taken too.
        return Link(from, to) is null ? NewName.Unsupported : NewName.Linked;
    }

    /// <summary>Gives a file another name, which nothing has.</summary>
    /// <returns>Null when this drive has no links.</returns>
    /// <exception cref="IOException">The name is taken, or the call failed.</exception>
    private protected virtual bool? Link(byte[] source, byte[] target) =>
        UnixCalls.Link(source, target) == 0 ? true
        : Marshal.GetLastPInvokeError()
            // The first is what Linux says for such a drive, FAT for example.
            is UnixCalls.NotPermitted
                or UnixCalls.LinuxNoCall
                or UnixCalls.LinuxNoSupport
                or UnixCalls.MacNoSupport
                or UnixCalls.MacNoOperation
            ? null
        : throw UnixCalls.Failure();

    /// <summary>Asks about an open file.</summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    internal UnixStatus Status(SafeFileHandle file) => Status(UnixCalls.Number(file));

    /// <summary>Asks about what has a path, without a right to read it.</summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    internal UnixStatus StatusOf(string path)
    {
        using var handle = OpenHandle(path, NameOnly);
        return Status(handle);
    }

    /// <summary>Opens a file for reading, without a lock and only to keep its number from another file.</summary>
    internal SafeFileHandle Keep(string path) => OpenHandle(path);

    /// <summary>
    /// Asks about a file that is still open and has the name. Its number is left out when the drive gives
    /// another one at each question or open, so that it says nothing.
    /// </summary>
    /// <param name="file">The open file.</param>
    /// <param name="path">Its path.</param>
    internal UnixStatus StatusAt(SafeFileHandle file, string path)
    {
        var status = Status(file);
        using var one = OpenHandle(path, NameOnly);
        using var two = OpenHandle(path, NameOnly);
        var node = Status(one).Node;
        // Two numbers that agree and are not ours are those of another file.
        return node == status.Node || node == Status(two).Node
            ? status
            : status with
            {
                Node = null,
            };
    }

    /// <summary>The device and number of a folder, or the device alone where numbers change.</summary>
    /// <returns>Null when there is no folder, empty when it cannot be asked.</returns>
    internal string? FolderId(string path)
    {
        try
        {
            using var folder = OpenHandle(path, NameOnly);
            var (_, _, device, node, _, _) = StatusAt(folder, path);
            return string.Create(CultureInfo.InvariantCulture, $"{device}:{node}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Directory.Exists(path) ? "" : null;
        }
    }

    /// <summary>The device and number of a file.</summary>
    /// <returns>Null when there is no file, empty when it cannot be asked or has no lasting number.</returns>
    internal string? FileId(string path)
    {
        try
        {
            using var file = OpenHandle(path, NameOnly);
            var (_, _, device, node, _, _) = StatusAt(file, path);
            return node is null
                ? ""
                : string.Create(CultureInfo.InvariantCulture, $"{device}:{node}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // What .NET says without an open is left.
            return File.Exists(path) ? "" : null;
        }
    }

    /// <summary>Tells whether a path leads to a file, by no link, and the file is empty.</summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    internal bool IsEmptyAt(string path, UnixStatus file)
    {
        try
        {
            using var found = Keep(path);
            var now = Status(found);
            return (now.Device, now.Length) == (file.Device, 0)
                && (file.Node is null || now.Node == file.Node)
                && new FileInfo(path).LinkTarget is null;
        }
        catch (Exception e)
            when (OsTraits.IsMissing(e) || e is UnauthorizedAccessException or NotAFileException)
        {
            // Something else, or nothing, has the name.
            return false;
        }
    }

    /// <summary>
    /// Flushes the names in a folder to the drive. Not every file system can, which is no failure.
    /// </summary>
    /// <exception cref="IOException">The drive is at fault.</exception>
    internal void FlushFolder(string folder)
    {
        try
        {
            using var handle = OpenHandle(folder);
            if (
                UnixCalls.Flush(UnixCalls.Number(handle)) < 0
                && Marshal.GetLastPInvokeError() == UnixCalls.DriveFault
            )
            {
                throw UnixCalls.Failure(UnixCalls.DriveFault);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // A folder can be open for writing and not for reading.
        }
    }

    private UnixStatus Status(int number) => StatusOf(number) ?? throw UnixCalls.Failure();

    /// <summary>The advisory lock .NET takes for the same sharing; its other files honor it.</summary>
    private static void Lock(int number, FileShare share)
    {
        var kind = share == FileShare.None ? _exclusive : _shared;
        // Another failure is that of a drive without locks.
        if (
            UnixCalls.LockFile(number, kind | _withoutWaiting) < 0
            && Marshal.GetLastPInvokeError()
                is var error
                    and (UnixCalls.LinuxHeld or UnixCalls.MacHeld)
        )
        {
            throw new IOException("Another program holds the file.", error);
        }
    }

    /// <summary>Takes back the lock; a failure leaves it to the close.</summary>
    private static void Unlock(SafeFileHandle handle)
    {
        var isKept = false;
        try
        {
            // Another thread could close it now, and the number would then be that of another file.
            handle.DangerousAddRef(ref isKept);
            _ = UnixCalls.LockFile(UnixCalls.Number(handle), _unlock);
        }
        catch (ObjectDisposedException)
        {
            // The close took back the lock.
        }
        finally
        {
            if (isKept)
            {
                handle.DangerousRelease();
            }
        }
    }
}
