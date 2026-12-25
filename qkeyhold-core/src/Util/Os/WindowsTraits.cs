using System.Buffers;
using System.Diagnostics;

namespace QKeyhold.Core.Util.Os;

/// <summary>Windows: the roaming application data folder.</summary>
public sealed class WindowsTraits : OsTraits
{
    private static readonly SearchValues<char> _notInNames = SearchValues.Create("<>:\"/\\|?*");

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

    /// <inheritdoc/>
    public override void MoveFile(string source, string target, TimeSpan patience) =>
        Retry(() => File.Move(source, target, overwrite: true), patience);

    /// <inheritdoc/>
    public override void DeleteFile(string path, TimeSpan patience) =>
        Retry(() => File.Delete(path), patience);

    /// <inheritdoc/>
    public override void CreateOwnerOnlyFolder(string path) => WindowsAccess.CreateFolder(path);

    /// <inheritdoc/>
    public override FileStream OpenOwnerOnly(string path, FileStreamOptions options) =>
        WindowsAccess.Open(path, options);

    /// <inheritdoc/>
    public override bool StoresAccess(string folder) => WindowsAccess.IsStored(folder);

    /// <summary>
    /// Repeats an operation that a scanner, an indexer or a program about to end can block by
    /// holding the file. A held file reports either exception; a missing one does not come back.
    /// </summary>
    private static void Retry(Action operation, TimeSpan patience)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                operation();
                return;
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException
                    && e is not (FileNotFoundException or DirectoryNotFoundException)
                    && Stopwatch.GetElapsedTime(start) < patience
                )
            {
                Thread.Sleep(20);
            }
        }
    }
}
