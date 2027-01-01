using System.Globalization;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Logging;

/// <summary>Writes the error that ends the program to its own file, for <see cref="UnhandledErrors"/>.</summary>
public static class CrashLog
{
    /// <summary>The number of crash files kept.</summary>
    public const int Kept = 10;

    /// <summary>The length the error is cut at.</summary>
    internal const int LongestError = 256 * 1024;

    /// <summary>
    /// Writes <c>crash-&lt;UTC time&gt;-&lt;pid&gt;.log</c> and deletes all but the newest files.
    /// </summary>
    /// <param name="folder">The log folder; created when missing.</param>
    /// <param name="os">Creates the folder and file for the user's account only.</param>
    /// <param name="heading">The first line, such as the program's version.</param>
    /// <param name="error">The error. The message of an exception is left out, see <see cref="FailureText"/>.</param>
    /// <returns>The file, or null when it cannot be written.</returns>
    public static string? Write(string folder, OsTraits os, string heading, object error)
    {
        try
        {
            os.CreateOwnerOnlyFolder(folder);
            var time = DateTime.UtcNow.ToString(
                "yyyyMMdd'T'HHmmssfff'Z'",
                CultureInfo.InvariantCulture
            );
            var path = SafePath.Child(folder, $"crash-{time}-{Environment.ProcessId}.log", os);
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
            };
            using (var writer = new StreamWriter(os.OpenOwnerOnly(path, options)))
            {
                writer.WriteLine(heading);
                writer.WriteLine(Clean(error is Exception e ? FailureText.Of(e) : $"{error}"));
            }
            var old = Directory
                .EnumerateFiles(folder, "crash-*.log")
                .OrderDescending(StringComparer.Ordinal)
                .Skip(Kept);
            foreach (var file in old)
            {
                Delete(file, os);
            }
            return path;
        }
        catch (Exception e)
            when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            // The program is ending on another error, which matters more. The last kind is what .NET throws
            // when the system limits the size of a file.
            return null;
        }
    }

    /// <summary>Deletes an old file; one that is held stays until the next crash.</summary>
    private static void Delete(string file, OsTraits os)
    {
        try
        {
            os.DeleteFile(file, TimeSpan.Zero);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The new file is written, which matters more.
        }
    }

    /// <summary>A thrown object can quote untrusted text.</summary>
    private static string Clean(string error) =>
        HostText
            .Clean(error, new(LongestError, Lines: true, Replacement: '_'))
            .ReplaceLineEndings();
}
