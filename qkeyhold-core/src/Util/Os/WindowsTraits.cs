using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;
using QKeyhold.Core.IO;

namespace QKeyhold.Core.Util.Os;

/// <summary>Windows: the roaming application data folder.</summary>
public sealed class WindowsTraits : OsTraits
{
    /// <summary>The error 231, which only a pipe gives, when another program is connected to it.</summary>
    private const int _allPipesBusy = unchecked((int)0x800700E7);

    private const string _unmonitored = "ExcludeClipboardContentFromMonitorProcessing";

    private static readonly SearchValues<char> _notInNames = SearchValues.Create("<>:\"/\\|?*");

    /// <summary>
    /// Keeps the heap out of the reports of Windows Error Reporting for this process, which it makes after an error in
    /// native code. Nothing is stored in the account.
    /// </summary>
    /// <returns>Why the system refused, or null.</returns>
    public override string? KeepOutOfDumps()
    {
        const int noHeap = 1;
        var result = WerSetFlags(noHeap);
        return result == 0 ? null : $"error 0x{result:X8}";
    }

    /// <inheritdoc/>
    public override void EndAfterError(string text) => WindowsEnd.Now(text);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WerSetFlags(int flags);

    /// <inheritdoc/>
    public override DesktopSource DesktopSource => DesktopSource.WindowMessages;

    /// <summary>
    /// The first keeps the text from every program that follows it, the history and the cloud of Windows
    /// included. The others tell those two alone, with the number 0 for no.
    /// </summary>
    public override IReadOnlyList<ClipboardMark> ClipboardMarks { get; } =
    [
        new(_unmonitored, new byte[4]),
        new("CanIncludeInClipboardHistory", new byte[4]),
        new("CanUploadToCloudClipboard", new byte[4]),
    ];

    /// <summary>
    /// The toolkit takes a clipboard that another program has open for one with foreign data, and does not ask
    /// again.
    /// </summary>
    public override IMarkedClipboard MarkedClipboard { get; } =
        new WindowsClipboard(new WindowsClipboardCalls(), _unmonitored);

    /// <inheritdoc/>
    public override string UserSettings(Func<string, string?> environment, string home)
    {
        var appData = environment("APPDATA");
        // A relative value would depend on the folder the program starts in.
        var root = Path.IsPathFullyQualified(appData ?? "")
            ? appData!
            : Path.Combine(home, "AppData", "Roaming");
        return Path.Combine(root, "QKeyhold");
    }

    /// <summary>
    /// Refuses a colon, which names a drive or a stream; a dot or blank at the end, which Windows
    /// drops; and a device name, which it recognizes before an extension too.
    /// </summary>
    /// <param name="name">The text.</param>
    public override bool IsFileName(string name) =>
        name.Length > 0
        && name[^1] is not ('.' or ' ')
        && !name.AsSpan().ContainsAny(_notInNames)
        && !name.AsSpan().ContainsAnyInRange('\0', '\x1F')
        && !IsDevice(name.Split('.')[0].TrimEnd(' ').ToUpperInvariant());

    private static bool IsDevice(string name) =>
        name
            is "CON"
                or "PRN"
                or "AUX"
                or "NUL"
                or "CONIN$"
                or "CONOUT$"
                or ['C', 'O', 'M', (>= '0' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3']
                or ['L', 'P', 'T', (>= '0' and <= '9') or '\u00B9' or '\u00B2' or '\u00B3'];

    /// <inheritdoc/>
    public override FileShare SingleWriter => FileShare.Read;

    /// <summary>All: a lock is mandatory here, and less would make another program's write fail.</summary>
    public override FileShare Reader => FileShare.ReadWrite | FileShare.Delete;

    /// <summary>
    /// The errors 32 and 33 for a file another program has open or locked, 303 for one that goes when its
    /// last holder closes it, and 1224 for one that is mapped into memory. Access denied is what a deletion
    /// that waits for a holder gives as well. Every other error, such as a taken name, stays.
    /// </summary>
    /// <param name="failure">What the operation threw.</param>
    public override bool CanBeHeld(Exception failure) =>
        failure is UnauthorizedAccessException
        || failure is IOException
            && (uint)failure.HResult is 0x80070020 or 0x80070021 or 0x8007012F or 0x800704C8;

    /// <summary>
    /// An open waits for nothing here. .NET refuses a device itself or opens it, as it does a pipe.
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <param name="access">Reading, writing or both.</param>
    /// <param name="share">What others may do meanwhile.</param>
    public override FileStream OpenExisting(string path, FileAccess access, FileShare share)
    {
        FileStream file;
        try
        {
            file = new FileStream(path, FileMode.Open, access, share, bufferSize: 0);
        }
        catch (Exception e)
            when (e is NotSupportedException or IOException { HResult: _allPipesBusy })
        {
            throw new NotAFileException();
        }
        try
        {
            RequireRegularFile(file);
            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public override void RequireRegularFile(FileStream file)
    {
        if (!WindowsAccess.IsOnDisk(file.SafeFileHandle))
        {
            throw new NotAFileException(WindowsAccess.IsNullDevice(file.SafeFileHandle));
        }
    }

    /// <summary>The errors 39, 112 and 1295: two for a full drive, one for the quota.</summary>
    /// <param name="failure">What the write threw.</param>
    public override bool IsDiskFull(Exception failure) =>
        failure is IOException && (uint)failure.HResult is 0x80070027 or 0x80070070 or 0x8007050F;

    /// <summary>The errors 80 and 183.</summary>
    /// <param name="failure">What the move threw.</param>
    public override bool IsTaken(Exception failure) =>
        failure is IOException && (uint)failure.HResult is 0x80070050 or 0x800700B7;

    /// <summary>
    /// By a move, which is one step. <c>ReplaceFile</c> of Windows is several, between which no file has the
    /// name.
    /// </summary>
    /// <param name="source">The new file.</param>
    /// <param name="target">The existing file.</param>
    /// <param name="patience">The longest wait for a held file.</param>
    public override void ReplaceFile(string source, string target, TimeSpan patience) =>
        MoveFile(source, target, patience);

    /// <inheritdoc/>
    public override void MoveNewFile(string source, string target, TimeSpan patience) =>
        Retry(() => File.Move(source, target, overwrite: false), patience);

    /// <inheritdoc/>
    public override void CopyAccess(string source, string target)
    {
        if (WindowsAccess.IsStored(Path.GetDirectoryName(target)!))
        {
            WindowsAccess.Copy(source, target);
        }
        const FileAttributes hidden = FileAttributes.Hidden;
        File.SetAttributes(
            target,
            File.GetAttributes(target) | (File.GetAttributes(source) & hidden)
        );
    }

    /// <summary>
    /// Asks for the mark "read-only". A list that forbids to write shows when the file is replaced.
    /// </summary>
    /// <param name="path">An existing file.</param>
    public override bool CanWrite(string path) =>
        !File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);

    /// <inheritdoc/>
    public override string DriveOf(string path) => Path.GetPathRoot(path)!;

    /// <inheritdoc/>
    public override void MoveFile(string source, string target, TimeSpan patience) =>
        Retry(() => File.Move(source, target, overwrite: true), patience);

    /// <inheritdoc/>
    public override void DeleteFile(string path, TimeSpan patience) =>
        Retry(() => File.Delete(path), patience);

    /// <inheritdoc/>
    public override void CreateOwnerOnlyFolder(string path) => WindowsAccess.CreateFolder(path);

    /// <inheritdoc/>
    public override void MakeOwnerOnly(string path)
    {
        if (WindowsAccess.IsStored(path))
        {
            WindowsAccess.MakeOwnerOnly(path);
        }
    }

    /// <inheritdoc/>
    protected override string? RealName(string path) => WindowsAccess.RealName(path);

    /// <inheritdoc/>
    public override string? FolderId(string folder) => WindowsAccess.FolderId(folder);

    /// <inheritdoc/>
    public override string? FileId(string path) => WindowsAccess.FileId(path);

    /// <inheritdoc/>
    /// <remarks>
    /// It follows links and junctions as the system would, one name at a time, and opens none of the places
    /// they lead to. A file whose content is only in the cloud counts too: its first use fetches it.
    /// </remarks>
    public override bool IsOnNetwork(string path)
    {
        try
        {
            return WindowsPath.LeadsToShare(
                path,
                WindowsAccess.DeviceOf,
                WindowsAccess.LinkOf,
                IsFileName
            );
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The caller asks the user.
            return true;
        }
    }

    /// <inheritdoc/>
    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options) =>
        WindowsAccess.Open(path, options);

    /// <inheritdoc/>
    public override void KeepHidden(string replaced, string path)
    {
        try
        {
            if (File.GetAttributes(replaced).HasFlag(FileAttributes.Hidden))
            {
                File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
            }
        }
        catch (Exception e) when (IsMissing(e))
        {
            // The first save.
        }
    }

    /// <inheritdoc/>
    public override FileStream CreateWithFolderAccess(string path, string replaced) =>
        new(
            path,
            new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                // Else the dispose repeats a write that failed, and can hide that the drive is full.
                BufferSize = 0,
            }
        );

    /// <inheritdoc/>
    public override bool WatchHoldsDrive => true;

    /// <inheritdoc/>
    public override bool StoresAccess(string folder) =>
        IsOnNetwork(folder) || WindowsAccess.IsStored(folder);

    /// <summary>
    /// Repeats an operation that a scanner, an indexer or a program about to end can block by
    /// holding the file. A held file reports either exception; a missing one does not come back.
    /// </summary>
    private void Retry(Action operation, TimeSpan patience)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception e) when (CanBeHeld(e) && Stopwatch.GetElapsedTime(start) < patience)
            {
                Thread.Sleep(20);
            }
        }
    }
}
