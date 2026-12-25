using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Config;

/// <summary>The folder that holds the settings, and why it was chosen.</summary>
/// <param name="Folder">The absolute folder; it need not exist.</param>
/// <param name="Mode">The rule that chose it.</param>
public sealed record SettingsLocation(string Folder, SettingsMode Mode)
{
    /// <summary>The file in the installation folder that selects portable mode.</summary>
    public const string PortableMarker = "portable.txt";

    /// <summary>
    /// Chooses the folder: the one given on the command line, else the installation folder when it
    /// holds <see cref="PortableMarker"/>, else the user's own.
    /// </summary>
    /// <param name="requested">
    /// The <c>--settings</c> value, or null. A relative one starts from the current folder.
    /// </param>
    /// <param name="installation">The folder of the running program.</param>
    /// <param name="os">The operating system's folder rules.</param>
    /// <param name="environment">Reads an environment variable; null when unset.</param>
    /// <param name="home">The user's home folder.</param>
    /// <exception cref="DirectoryNotFoundException">
    /// The user's own folder applies and <paramref name="home"/> is not a full path.
    /// </exception>
    /// <exception cref="IOException">
    /// <paramref name="requested"/> leads to a file or names a device or a stream.
    /// </exception>
    public static SettingsLocation Resolve(
        string? requested,
        string installation,
        OsTraits os,
        Func<string, string?> environment,
        string home
    )
    {
        if (requested is not null)
        {
            var chosen = ConfiguredPath.Resolve(
                requested,
                Environment.CurrentDirectory,
                PathKind.FolderOrMissing,
                os
            );
            return new SettingsLocation(chosen, SettingsMode.Requested);
        }
        if (File.Exists(Path.Combine(installation, PortableMarker)))
        {
            return new SettingsLocation(Path.GetFullPath(installation), SettingsMode.Portable);
        }
        var folder = os.UserSettings(environment, home);
        // A relative one would take the settings of whoever filled the current folder.
        return Path.IsPathFullyQualified(folder)
            ? new SettingsLocation(folder, SettingsMode.User)
            : throw new DirectoryNotFoundException("The user's home folder is not known.");
    }
}
