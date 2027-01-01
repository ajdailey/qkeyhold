using System.Runtime.InteropServices;
using QKeyhold.Core.IO;

namespace QKeyhold.Core.Util.Os;

/// <summary>
/// The values and seams that differ by operating system. <see cref="Current"/> is the only place
/// that reads the running system's identity; tests create the class they need.
/// </summary>
public abstract class OsTraits
{
    private readonly Lazy<SecureKeyboard> _secureKeyboard;

    /// <summary>Creates the traits. It reads nothing from the system.</summary>
    protected OsTraits() =>
        _secureKeyboard = new Lazy<SecureKeyboard>(() => new SecureKeyboard(SecureInput));

    /// <summary>The traits of the running operating system.</summary>
    public static OsTraits Current { get; } = Detect();

    /// <summary>The per-user settings folder.</summary>
    /// <param name="environment">Reads an environment variable; null when unset.</param>
    /// <param name="home">The user's home folder.</param>
    public abstract string UserSettings(Func<string, string?> environment, string home);

    /// <summary>The cursor that shows while the user waits for a background task.</summary>
    public virtual BusyCursor BusyCursor => BusyCursor.ArrowWithProgress;

    /// <summary>True where the system has a menu bar with an application menu, as macOS does.</summary>
    public virtual bool HasApplicationMenu => false;

    /// <summary>
    /// True where Cmd, not Ctrl, is the modifier of the shortcuts and Option types characters, as on
    /// macOS.
    /// </summary>
    public virtual bool HasCommandKey => false;

    /// <summary>
    /// True where dead keys work only through an input method. Elsewhere a password field turns it
    /// off, so it cannot learn what is typed.
    /// </summary>
    public virtual bool DeadKeysNeedInputMethod => false;

    /// <summary>Keeps typed keys from other programs, where the system can. One for the program.</summary>
    public SecureKeyboard SecureKeyboard => _secureKeyboard.Value;

    /// <summary>The system's switch for <see cref="SecureKeyboard"/>.</summary>
    protected virtual ISecureInput SecureInput => new NoSecureInput();

    /// <summary>How the system tells that it sleeps or that the session is locked.</summary>
    public virtual DesktopSource DesktopSource => DesktopSource.MessageBus;

    /// <summary>
    /// What goes onto the clipboard beside a secret, so that programs which keep a history of it or send it
    /// to other computers leave it out. Each program decides itself whether it follows a mark.
    /// </summary>
    public virtual IReadOnlyList<ClipboardMark> ClipboardMarks => [];

    /// <summary>
    /// Takes marked data back, or null where the toolkit knows for sure whether its own data is still there.
    /// </summary>
    public virtual IMarkedClipboard? MarkedClipboard => null;

    /// <summary>The .NET runtime, for example <c>.NET 10.0.5</c>.</summary>
    public static string Runtime => RuntimeInformation.FrameworkDescription;

    /// <summary>The operating system and the program's processor architecture.</summary>
    public static string Description =>
        $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture})";

    /// <summary>
    /// Tells whether a text is a plain name of one file or folder: not a path, <c>..</c>, a device
    /// or a stream, and not changed by the system when it creates the file.
    /// </summary>
    /// <param name="name">The text.</param>
    public abstract bool IsFileName(string name);

    /// <summary>
    /// The sharing with which a writer keeps a second writer out while other programs read the
    /// file.
    /// </summary>
    public abstract FileShare SingleWriter { get; }

    /// <summary>
    /// The sharing with which a reader lets other programs write, and still finds a file held that
    /// <see cref="SingleWriter"/> keeps for one writer alone.
    /// </summary>
    public abstract FileShare Reader { get; }

    /// <summary>
    /// Opens an existing file, without a buffer: one would keep a part of a key file. A pipe, a socket or
    /// a device is refused at once, by what was opened and not by a look at the path before.
    /// </summary>
    /// <param name="path">The full path; a link is followed.</param>
    /// <param name="access">Reading, writing or both.</param>
    /// <param name="share">What others may do meanwhile.</param>
    /// <exception cref="NotAFileException">The path leads to something else.</exception>
    /// <exception cref="IOException">It is missing, held or cannot be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not, or it is a folder.</exception>
    public abstract FileStream OpenExisting(string path, FileAccess access, FileShare share);

    /// <summary>
    /// Requires that an open file is one. For a file opened in another way than by <see cref="OpenExisting"/>.
    /// </summary>
    /// <param name="file">The open file.</param>
    /// <exception cref="NotAFileException">It is a pipe, a socket or a device.</exception>
    /// <exception cref="UnauthorizedAccessException">It is a folder.</exception>
    public abstract void RequireRegularFile(FileStream file);

    /// <summary>
    /// Tells whether a failure can come from a file that another program holds, so that another try can
    /// succeed. A missing file is never held, nor is a pipe or a device.
    /// </summary>
    /// <param name="failure">What the operation threw.</param>
    public abstract bool CanBeHeld(Exception failure);

    /// <summary>Tells whether a write failed for want of space on the drive or in a quota.</summary>
    /// <param name="failure">What the write threw.</param>
    public abstract bool IsDiskFull(Exception failure);

    /// <summary>Tells whether <see cref="MoveNewFile"/> did nothing because the name is taken.</summary>
    /// <param name="failure">What it threw.</param>
    public abstract bool IsTaken(Exception failure);

    /// <summary>The time a move or delete off the UI thread may wait for a held file.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Renames a file over the target. On Windows a file another program holds open cannot be
    /// moved or replaced, so the call tries again until the patience runs out.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="target">The target; an existing file is replaced.</param>
    /// <param name="patience">The longest wait; zero on the UI thread.</param>
    /// <exception cref="IOException">The file could not be moved.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not, or it is held.</exception>
    public abstract void MoveFile(string source, string target, TimeSpan patience);

    /// <summary>
    /// Puts a new file in the place of an existing one in the same folder, in one step: at each moment
    /// the old or the new file stands whole under the name. The new file keeps its own access rights.
    /// </summary>
    /// <param name="source">The new file.</param>
    /// <param name="target">The existing file.</param>
    /// <param name="patience">The longest wait for a held file; zero on the UI thread.</param>
    /// <exception cref="IOException">It failed. Which file is there has to be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not, or a file is held.</exception>
    public abstract void ReplaceFile(string source, string target, TimeSpan patience);

    /// <summary>Renames a file as <see cref="MoveFile"/> does, but never over an existing one.</summary>
    /// <param name="source">The file.</param>
    /// <param name="target">The new name.</param>
    /// <param name="patience">The longest wait for a held file; zero on the UI thread.</param>
    /// <exception cref="IOException">The target exists, or the file could not be moved.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not, or it is held.</exception>
    public abstract void MoveNewFile(string source, string target, TimeSpan patience);

    /// <summary>
    /// Flushes the names in a folder to the drive, so that a rename lasts through a power failure. Windows
    /// has no call for that, and a file system that cannot do it is no failure.
    /// </summary>
    /// <param name="folder">An existing folder.</param>
    /// <exception cref="IOException">The drive is at fault.</exception>
    public virtual void FlushFolder(string folder) { }

    /// <summary>
    /// The path in the spelling of the system, with links resolved, or as given where the system does not
    /// tell. Two spellings of one file give one path. The part that does not exist stays as it is.
    /// </summary>
    /// <param name="path">A full path without <c>..</c>.</param>
    public string RealPath(string path)
    {
        var missing = new Stack<string>();
        for (var part = path; ; )
        {
            try
            {
                if (RealName(part) is { } name)
                {
                    return missing.Aggregate(name, Path.Join);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The folder above can answer.
            }
            if (Path.GetDirectoryName(part) is not { } parent)
            {
                return path;
            }
            missing.Push(Path.GetFileName(part));
            part = parent;
        }
    }

    /// <summary>The path the system has for an existing file or folder, or null.</summary>
    /// <param name="path">The full path.</param>
    /// <exception cref="IOException">It is missing or cannot be opened.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not open it.</exception>
    protected abstract string? RealName(string path);

    /// <summary>
    /// Tells a folder from every other one while its drive is mounted: a drive that is gone leaves no
    /// folder, or an empty one, at the same path.
    /// </summary>
    /// <param name="folder">The full path.</param>
    /// <returns>Null when there is no folder; empty when there is one and the system tells no more.</returns>
    public abstract string? FolderId(string folder);

    /// <summary>Tells a file from every other one on the drives that are mounted now.</summary>
    /// <param name="path">The full path; a link is followed.</param>
    /// <returns>Null when there is no file; empty when there is one and the system tells no more.</returns>
    public abstract string? FileId(string path);

    /// <summary>
    /// Tells whether a use of a path can make this computer contact another one, without such a use. True
    /// when the system does not say.
    /// </summary>
    /// <param name="path">A full path; it need not exist.</param>
    public abstract bool IsOnNetwork(string path);

    /// <summary>
    /// Keeps the program running when it reaches the size the account allows for a file: the write fails
    /// instead. Linux and macOS end a program otherwise, with a copy of its memory on the drive. It lasts
    /// until the process ends, as the signal of the last write can arrive late.
    /// </summary>
    public virtual void SurviveSizeLimit() { }

    /// <summary>
    /// Keeps the memory of this process out of the files the system writes when a program crashes, as far as
    /// a program can ask for that. Call it before the first secret. Programs started from here inherit it on
    /// Linux and macOS.
    /// </summary>
    /// <returns>Why the system refused, or null.</returns>
    public virtual string? KeepOutOfDumps() => null;

    /// <summary>
    /// Writes a text to standard error and ends the process, with an exit code that says failure. On Windows it ends
    /// before the system makes a report of its memory, so there is no entry in the event log either.
    /// </summary>
    /// <param name="text">What went wrong, without a private text.</param>
    public virtual void EndAfterError(string text) => Environment.FailFast(text);

    /// <summary>
    /// Loads a library that comes with the program before the system can load its own version of it, where the
    /// two would get mixed up. Call it before the toolkit starts.
    /// </summary>
    /// <param name="name">Its name without an extension.</param>
    /// <returns>Why it was not loaded, or null.</returns>
    public virtual string? LoadAhead(string name) => null;

    /// <summary>
    /// Takes every message bus that can be on another computer out of the environment. The toolkit and
    /// other libraries connect to what it names. Call it before the toolkit starts.
    /// </summary>
    /// <returns>The names of the variables that were changed.</returns>
    public virtual IReadOnlyList<string> RefuseRemoteBuses() => [];

    /// <summary>The time of the system, whose measure goes on while the computer sleeps.</summary>
    public virtual TimeProvider Clock => TimeProvider.System;

    /// <summary>Gives a file the access rights of another one.</summary>
    /// <remarks>
    /// Windows: the access list. Linux and macOS: mode, group and access list; when the account may not give
    /// the group or the list, only the account has rights. The owner is always the account, and extended
    /// attributes are not copied.
    /// </remarks>
    /// <param name="source">The file with the rights.</param>
    /// <param name="target">The file that gets them.</param>
    /// <exception cref="IOException">They could not be read or set.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public abstract void CopyAccess(string source, string target);

    /// <summary>
    /// Tells whether the user lets this account change the content of a file. A move over a file does
    /// not ask for that. True when the answer is not known, because a program holds the file.
    /// </summary>
    /// <param name="path">An existing file.</param>
    /// <exception cref="IOException">The file is missing.</exception>
    public abstract bool CanWrite(string path);

    /// <summary>The root of the drive or mounted file system that holds a path.</summary>
    /// <param name="path">A full path; it need not exist.</param>
    public abstract string DriveOf(string path);

    /// <summary>Deletes a file, waiting as <see cref="MoveFile"/> does; a missing one is fine.</summary>
    /// <param name="path">The file.</param>
    /// <param name="patience">The longest wait; zero on the UI thread.</param>
    /// <exception cref="IOException">The file could not be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not, or it is held.</exception>
    public abstract void DeleteFile(string path, TimeSpan patience);

    /// <summary>Creates a missing folder, and its missing parents, for this account only.</summary>
    /// <param name="path">The folder; an existing one keeps its permissions.</param>
    public abstract void CreateOwnerOnlyFolder(string path);

    /// <summary>
    /// Takes the rights of everybody else from a folder that holds data of this program alone.
    /// </summary>
    /// <param name="path">An existing folder.</param>
    /// <exception cref="IOException">They could not be read or set.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public abstract void MakeOwnerOnly(string path);

    /// <summary>
    /// On Windows, hides a file when the one it is about to replace is hidden. Its access list is its own.
    /// </summary>
    /// <param name="replaced">The old file; can be missing.</param>
    /// <param name="path">The new file, closed.</param>
    /// <exception cref="IOException">The mark could not be read or set.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public virtual void KeepHidden(string replaced, string path) { }

    /// <summary>
    /// Opens a file. One it creates is for this account only; an existing one keeps its
    /// permissions. Every file of the program itself is created here.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How to open it; can be changed.</param>
    /// <exception cref="IOException">The file could not be opened or created.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public abstract FileStream OpenOwnerOnly(string path, FileStreamOptions options);

    /// <summary>
    /// Creates a file that will replace another or be new, for what the user saves. A new one gets the access
    /// its folder gives any new file. On Linux and macOS one that replaces a file has that file's permission
    /// bits from the start; on Windows it gets the folder's access too, and the old file's own list goes.
    /// </summary>
    /// <param name="path">The file to create.</param>
    /// <param name="replaced">The file it will replace, in the same folder; can be missing.</param>
    /// <exception cref="IOException">The file could not be created.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public abstract FileStream CreateWithFolderAccess(string path, string replaced);

    /// <summary>
    /// True where a folder that is watched keeps its drive from being removed, as on Windows, where the
    /// watch also goes on in silence after the drive was pulled out.
    /// </summary>
    public virtual bool WatchHoldsDrive => false;

    /// <summary>
    /// Tells whether the program can keep its files in a folder from other accounts. A drive that stores no
    /// access rights, such as a FAT one, gives all its files the same ones. True when the system does not say.
    /// </summary>
    /// <remarks>A folder on another computer is not asked, and counts as true.</remarks>
    /// <param name="folder">A full path; the folder need not exist.</param>
    public abstract bool StoresAccess(string folder);

    /// <summary>Whether an operation failed because there is no such file or folder.</summary>
    /// <param name="failure">What the operation threw.</param>
    public static bool IsMissing(Exception failure) =>
        failure is FileNotFoundException or DirectoryNotFoundException;

    private static OsTraits Detect()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsTraits();
        }
        return OperatingSystem.IsMacOS() ? new MacTraits() : new LinuxTraits();
    }
}
