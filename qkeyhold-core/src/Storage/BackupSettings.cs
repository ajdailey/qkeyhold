using QKeyhold.Core.Config;

namespace QKeyhold.Core.Storage;

/// <summary>Where backups go and how many are kept.</summary>
/// <param name="Folder">The full path of the folder for the backups of all databases.</param>
/// <param name="Count">The most for each database; 0 makes none and leaves those that are there.</param>
/// <param name="IsPortable">
/// True when the program runs from a drive that is carried around, whose letter or mount point changes.
/// </param>
public sealed record BackupSettings(string Folder, int Count, bool IsPortable)
{
    /// <summary>How many are kept unless the user chooses otherwise.</summary>
    public const int DefaultCount = 5;

    /// <summary>The most for each database, not negative.</summary>
    public int Count { get; } =
        Count >= 0 ? Count : throw new ArgumentOutOfRangeException(nameof(Count));

    /// <summary>The folder, which nothing else is allowed to change: the property below depends on it.</summary>
    public string Folder { get; } = Folder;

    /// <summary>
    /// Whether the folder is that of <see cref="Default"/>, which holds data of this program alone. One the
    /// user chose keeps its rights.
    /// </summary>
    public bool IsDefaultFolder { get; private init; }

    /// <summary>The default for a settings folder; in portable mode it is on the same drive.</summary>
    /// <param name="location">The settings folder.</param>
    public static BackupSettings Default(SettingsLocation location) =>
        new(
            Path.Combine(location.Folder, "backups"),
            DefaultCount,
            location.Mode == SettingsMode.Portable
        )
        {
            IsDefaultFolder = true,
        };
}
