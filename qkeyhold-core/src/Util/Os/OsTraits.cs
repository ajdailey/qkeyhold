using System.Runtime.InteropServices;

namespace QKeyhold.Core.Util.Os;

/// <summary>
/// The values and seams that differ by operating system. <see cref="Current"/> is the only place
/// that reads the running system's identity; tests create the class they need.
/// </summary>
public abstract class OsTraits
{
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
    /// Opens a file. One it creates is for this account only; an existing one keeps its
    /// permissions. Every file of the program is created here.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How to open it; can be changed.</param>
    /// <exception cref="IOException">The file could not be opened or created.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not.</exception>
    public abstract FileStream OpenOwnerOnly(string path, FileStreamOptions options);

    /// <summary>
    /// Tells whether the drive of a folder stores who may read a file. On a Windows drive that
    /// does not, such as a FAT one, every account can read every file.
    /// </summary>
    /// <param name="folder">A full path; the folder need not exist.</param>
    public virtual bool StoresAccess(string folder) => true;

    private static OsTraits Detect()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsTraits();
        }
        return OperatingSystem.IsMacOS() ? new MacTraits() : new LinuxTraits();
    }
}
