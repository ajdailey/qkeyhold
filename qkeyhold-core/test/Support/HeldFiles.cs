using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Testing;

/// <summary>
/// The files that a child process held. On Windows one can stay in use for a moment after the process was
/// ended, and the folder cannot be deleted then.
/// </summary>
internal static class HeldFiles
{
    /// <summary>
    /// Fails by name while a file in a folder is held. A test that ends a process calls it once it has closed
    /// its own files. Only Windows gets time: Linux and macOS close the files with the process.
    /// </summary>
    /// <remarks>
    /// Not seen: on macOS a file that this process has open without a lock; on Windows one that it closes, or a
    /// collection does, before the wait is over; in both cases one that is deleted.
    /// </remarks>
    /// <param name="folder">The folder of the test.</param>
    internal static async Task ReleasedAsync(string folder)
    {
        if (!OperatingSystem.IsWindows())
        {
            if (FirstIn(folder) is { } first)
            {
                Assert.Fail($"A file is still held: {first}");
            }
            return;
        }
        string? held = null;
        await Wait.Until(
            () => Task.FromResult((held = FirstIn(folder)) is null),
            () => $"a file that is still held: {held}"
        );
    }

    /// <summary>
    /// The first file that somebody has open, or null. On Linux and macOS a lock tells that, and Linux also
    /// lists what this process has open.
    /// </summary>
    /// <param name="folder">The folder, with those below it.</param>
    internal static string? FirstIn(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).FirstOrDefault(IsHeld)
        ?? (OperatingSystem.IsLinux() ? OwnIn(folder) : null);

    private static string? OwnIn(string folder) =>
        new DirectoryInfo("/proc/self/fd")
            .EnumerateFileSystemInfos()
            .Select(number => number.LinkTarget)
            .FirstOrDefault(path =>
                path?.StartsWith(folder + "/", StringComparison.Ordinal) == true
            );

    private static bool IsHeld(string path)
    {
        try
        {
            OsTraits.Current.OpenExisting(path, FileAccess.Read, FileShare.None).Dispose();
            return false;
        }
        catch (Exception e) when (OsTraits.IsMissing(e) || e is NotAFileException)
        {
            // Gone since the list was made, or a pipe or socket, which nobody can hold.
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows says the second of a file that is being deleted.
            return true;
        }
    }
}
