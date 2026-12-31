using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using QKeyhold.Core.IO;

namespace QKeyhold.Core.Util.Os;

/// <summary>What Linux and macOS share: file modes.</summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "OsTraits.Current creates these classes on Linux and macOS only."
)]
public abstract class UnixTraits : OsTraits
{
    private const UnixFileMode _file = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode _folder = _file | UnixFileMode.UserExecute;

    /// <summary>Reading, writing and executing, without the bits that change who runs a file.</summary>
    private const UnixFileMode _permissions = (UnixFileMode)0b111_111_111;

    /// <inheritdoc/>
    public override bool IsFileName(string name) =>
        name is not ("" or "." or "..") && !name.AsSpan().ContainsAny('/', '\0');

    /// <summary>
    /// None: .NET takes an exclusive advisory lock only for this value, and only .NET programs
    /// honor the lock.
    /// </summary>
    public override FileShare SingleWriter => FileShare.None;

    /// <summary>Read: .NET takes a shared advisory lock for it, which no other program notices.</summary>
    public override FileShare Reader => FileShare.Read;

    /// <summary>
    /// Locks, a busy file, and one that another computer replaced. Everything else, such as a fault of the
    /// drive or missing rights, stays.
    /// </summary>
    /// <param name="failure">What the operation threw.</param>
    public override bool CanBeHeld(Exception failure) =>
        failure
            is IOException
            {
                HResult: UnixCalls.LinuxHeld
                    or UnixCalls.MacHeld
                    or UnixCalls.Busy
                    or UnixCalls.RunningProgram
                    or UnixCalls.LinuxReplaced
                    or UnixCalls.MacReplaced
            };

    /// <summary>.NET passes the number of the system on: no space, and the quota on Linux and macOS.</summary>
    /// <param name="failure">What the write threw.</param>
    public override bool IsDiskFull(Exception failure) =>
        failure is IOException { HResult: 28 or 122 or 69 };

    /// <inheritdoc/>
    public override bool IsTaken(Exception failure) =>
        failure is IOException { HResult: UnixCalls.IsThere };

    /// <inheritdoc/>
    public override void ReplaceFile(string source, string target, TimeSpan patience) =>
        MoveFile(source, target, patience);

    /// <inheritdoc/>
    public override void MoveNewFile(string source, string target, TimeSpan patience)
    {
        switch (Files.MoveNew(source, target))
        {
            case NewName.Linked:
                DeleteOldName(source);
                break;
            case NewName.Unsupported:
                ClaimAndMove(source, target);
                break;
        }
    }

    /// <summary>The file has its new name, so a failure here is none of the move.</summary>
    private static void DeleteOldName(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (IsOfDrive(e))
        {
            // The caller deletes the old name as well, and reports it when that fails too.
        }
    }

    /// <summary>
    /// Takes the name with an empty file, which the system creates only when nothing has the name, and
    /// replaces that file. Another program can put a file there or write into this one between the last
    /// check and the rename, which nothing here can exclude.
    /// </summary>
    private void ClaimAndMove(string source, string target)
    {
        UnixStatus? claim = null;
        try
        {
            SafeFileHandle kept;
            using (
                var made = OpenOwnerOnly(
                    target,
                    new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        Share = FileShare.ReadWrite | FileShare.Delete,
                        BufferSize = 0,
                    }
                )
            )
            {
                claim = Files.Status(made.SafeFileHandle);
                claim = Files.StatusAt(made.SafeFileHandle, target);
                kept = Files.Keep(target);
            }
            // Both are closed before the rename: a mounted drive can write a file back when it is closed, or
            // keep one that is replaced while open under another name.
            using (kept)
            {
                if (
                    (claim.Value.Node is { } node && Files.Status(kept).Node != node)
                    || !Files.IsEmptyAt(target, claim.Value)
                )
                {
                    throw new IOException("Another file has the name.", UnixCalls.IsThere);
                }
            }
            File.Move(source, target, overwrite: true);
        }
        catch (Exception e) when (claim is not null && IsOfDrive(e))
        {
            RemoveClaim(target, claim.Value);
            throw;
        }
    }

    /// <summary>Deletes the empty file, unless the name leads to another one or it has content.</summary>
    private void RemoveClaim(string path, UnixStatus claim)
    {
        try
        {
            if (Files.IsEmptyAt(path, claim))
            {
                File.Delete(path);
            }
        }
        catch (Exception e) when (IsOfDrive(e))
        {
            // The caller hears of the first failure. The empty file stays.
        }
    }

    private static bool IsOfDrive(Exception e) => e is IOException or UnauthorizedAccessException;

    /// <inheritdoc/>
    public override void FlushFolder(string folder) => Files.FlushFolder(folder);

    /// <inheritdoc/>
    protected override string? RealName(string path) => Files.RealName(path);

    /// <inheritdoc/>
    public override string? FolderId(string folder) => Files.FolderId(folder);

    /// <inheritdoc/>
    public override string? FileId(string path) => Files.FileId(path);

    /// <inheritdoc/>
    /// <remarks>
    /// It follows the links as the system would, and asks the list of mounts before it touches a folder: a
    /// share whose computer is gone answers nothing, and one of autofs is mounted by the first use.
    /// </remarks>
    public override bool IsOnNetwork(string path)
    {
        try
        {
            return UnixPath.LeadsToShare(path, ShareList(), LinkOf);
        }
        catch (Exception e) when (IsOfDrive(e) || e is ArgumentException)
        {
            // The last is for a path that is no text. The caller asks the user.
            return true;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// It writes nothing. The list of mounts tells the drive, as these drives report no failure when a mode is
    /// set: they ignore it.
    /// </remarks>
    public override bool StoresAccess(string folder)
    {
        try
        {
            return UnixPath.Reach(folder, ShareList(), LinkOf) is not { } place
                || !IsOpenDrive(Files.StatusOf(place));
        }
        catch (Exception e) when (IsOfDrive(e) || e is ArgumentException)
        {
            // Nothing is known against the drive.
            return true;
        }
    }

    /// <summary>
    /// Tells whether a folder is on a drive that stores no access rights and is open to other accounts.
    /// </summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    private protected virtual bool IsOpenDrive(UnixStatus folder) =>
        new LinuxMounts(MountList()).IsOpenDrive(folder);

    /// <summary>The mounts of Linux as <see cref="LinuxMounts"/> takes them.</summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    private protected virtual string MountList() => File.ReadAllText("/proc/self/mountinfo");

    /// <summary>Where a link leads, empty for what is no link, and null for nothing.</summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not look into the folder.</exception>
    private protected virtual string? LinkOf(string path)
    {
        // It asks for the link alone. Every other question of .NET goes to where a link leads too.
        if (new FileInfo(path).LinkTarget is { } target)
        {
            return target;
        }
        try
        {
            File.GetAttributes(path);
            return "";
        }
        catch (Exception e) when (IsMissing(e))
        {
            // The answer asked for.
            return null;
        }
    }

    /// <summary>
    /// Reads the mounts of the system. The answer tells whether a folder is the root of one that can
    /// contact another computer.
    /// </summary>
    /// <exception cref="IOException">The system does not tell.</exception>
    private protected virtual Func<string, bool> ShareList() =>
        new LinuxMounts(MountList()).IsShare;

    /// <summary>Never disposed: a registration nobody holds would end with the next collection.</summary>
    private static PosixSignalRegistration? _sizeLimit;

    /// <inheritdoc/>
    public override void SurviveSizeLimit()
    {
        // SIGXFSZ, which has no name in .NET.
        const PosixSignal sizeLimit = (PosixSignal)25;
        _sizeLimit ??= PosixSignalRegistration.Create(sizeLimit, signal => signal.Cancel = true);
    }

    /// <inheritdoc/>
    public override void CopyAccess(string source, string target) =>
        Files.CopyAccess(source, target);

    /// <summary>The calls of the system that .NET does not have; Linux unless overridden.</summary>
    private protected virtual UnixFile Files { get; } = new LinuxFile();

    /// <inheritdoc/>
    public override FileStream OpenExisting(string path, FileAccess access, FileShare share) =>
        Files.Open(path, access, share);

    /// <inheritdoc/>
    public override void RequireRegularFile(FileStream file) =>
        Files.RequireFile(file.SafeFileHandle);

    /// <summary>Asks by opening the file for writing, which covers access lists and changes nothing.</summary>
    /// <param name="path">An existing file.</param>
    public override bool CanWrite(string path)
    {
        try
        {
            using var file = OpenExisting(
                path,
                FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete
            );
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // The answer asked for.
            return false;
        }
        catch (IOException e) when (e is not NotAFileException && !IsMissing(e))
        {
            // 30: the file system is mounted for reading only.
            return e.HResult != 30;
        }
    }

    /// <inheritdoc/>
    public override string DriveOf(string path) =>
        DriveInfo
            .GetDrives()
            .Select(drive => drive.Name)
            .Where(root =>
                root == "/" || path == root || path.StartsWith(root + "/", StringComparison.Ordinal)
            )
            .MaxBy(root => root.Length)
        ?? "/";

    /// <inheritdoc/>
    public override void MoveFile(string source, string target, TimeSpan patience) =>
        File.Move(source, target, overwrite: true);

    /// <inheritdoc/>
    public override void DeleteFile(string path, TimeSpan patience) => File.Delete(path);

    /// <inheritdoc/>
    public override void CreateOwnerOnlyFolder(string path)
    {
        var missing = new Stack<string>();
        // A full path ends at the root, which exists; a relative one would not end.
        for (
            var part = Path.GetFullPath(path);
            !Directory.Exists(part);
            part = Path.GetDirectoryName(part)!
        )
        {
            missing.Push(part);
        }
        // One call for all would give the mode to the last one only.
        foreach (var part in missing)
        {
            CreateFolder(part);
        }
    }

    /// <summary>Creates one folder in an existing one.</summary>
    /// <param name="path">The folder.</param>
    private protected virtual void CreateFolder(string path) =>
        Directory.CreateDirectory(path, _folder);

    /// <inheritdoc/>
    public override void MakeOwnerOnly(string path)
    {
        if ((File.GetUnixFileMode(path) & ~_folder) != 0)
        {
            File.SetUnixFileMode(path, _folder);
        }
    }

    /// <summary>How often the name may come or go between two tries.</summary>
    private const int _opens = 10;

    /// <inheritdoc/>
    /// <remarks>
    /// .NET only creates, where nothing has the name. Its open of a pipe waits for the other end, and a look
    /// before it could be at another file than the one it opens.
    /// </remarks>
    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
    {
        var mode = options.Mode;
        for (var left = _opens; mode != FileMode.CreateNew; left--)
        {
            try
            {
                return OpenAsItIs(path, mode, options);
            }
            catch (Exception e)
                when (IsMissing(e) && mode is not (FileMode.Open or FileMode.Truncate))
            {
                // The next step creates it.
            }
            try
            {
                return CreateOwnerOnly(WhereMade(path), options);
            }
            catch (Exception e) when (IsTaken(e) && left > 0)
            {
                // Somebody created it since.
            }
        }
        return CreateOwnerOnly(path, options);
    }

    /// <summary>
    /// The place where the system would make a missing file: a link to one has the name. The system resolves
    /// each folder, as .NET takes ".." out of the text.
    /// </summary>
    private string WhereMade(string path)
    {
        if (!path.StartsWith('/'))
        {
            path = $"{Environment.CurrentDirectory}/{path}";
        }
        // The open before has refused a circle, and one that is new gives a name that is taken.
        for (var left = UnixPath.MostLinks; left > 0; left--)
        {
            if (new FileInfo(path).LinkTarget is not { } target)
            {
                break;
            }
            if (!target.StartsWith('/'))
            {
                target = $"{Path.GetDirectoryName(path)}/{target}";
            }
            path = $"{FolderOf(target)}/{Path.GetFileName(target)}";
        }
        return path;
    }

    /// <exception cref="DirectoryNotFoundException">
    /// The path passes a missing folder, also one that a ".." takes out of the text.
    /// </exception>
    private string FolderOf(string path)
    {
        const string missing = "A link leads through a missing folder.";
        try
        {
            return RealName(Path.GetDirectoryName(path)!)
                ?? throw new DirectoryNotFoundException(missing);
        }
        catch (FileNotFoundException)
        {
            throw new DirectoryNotFoundException(missing);
        }
    }

    private FileStream OpenAsItIs(string path, FileMode mode, FileStreamOptions options)
    {
        var file = OpenExisting(path, options.Access, options.Share);
        try
        {
            switch (mode)
            {
                case FileMode.Open or FileMode.OpenOrCreate:
                    break;
                case FileMode.Append:
                    file.Seek(0, SeekOrigin.End);
                    break;
                default:
                    file.SetLength(0);
                    break;
            }
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>Creates a file, which has the mode from the start.</summary>
    /// <param name="path">A path that nothing has.</param>
    /// <param name="options">How to open it; gets mode and rights.</param>
    private protected virtual FileStream CreateOwnerOnly(string path, FileStreamOptions options)
    {
        (options.Mode, options.UnixCreateMode) = (FileMode.CreateNew, _file);
        return new FileStream(path, options);
    }

    /// <inheritdoc/>
    public override FileStream CreateWithFolderAccess(string path, string replaced)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            // Else the dispose repeats a write that failed, and can hide that the drive is full.
            BufferSize = 0,
        };
        var old = new FileInfo(replaced);
        // A link is replaced itself, and its own bits are those of no file.
        if (!old.Exists || old.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return new FileStream(path, options);
        }
        // Closed to others until it has the old bits, so nobody opens it who could not read the old file.
        var stream = OpenOwnerOnly(path, options);
        try
        {
            // A list from the folder has no effect while the file is closed to others, but the bits would
            // give it one.
            Files.RemoveList(stream.SafeFileHandle);
            File.SetUnixFileMode(stream.SafeFileHandle, old.UnixFileMode & _permissions);
            return stream;
        }
        catch
        {
            stream.Dispose();
            File.Delete(path);
            throw;
        }
    }
}
