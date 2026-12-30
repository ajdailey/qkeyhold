using QKeyhold.Core.Config;

namespace QKeyhold.Core.Storage;

/// <summary>Where recovery files go and when they are written.</summary>
/// <param name="Folder">The full path of their folder, which holds data of this program alone.</param>
/// <param name="Interval">The time between two looks for edits that no file has.</param>
/// <param name="LockLimit">
/// The longest time a session keeps its key after a lock, to write the file and to end a running save.
/// </param>
public sealed record RecoverySettings(string Folder, TimeSpan Interval, TimeSpan LockLimit)
{
    /// <summary>
    /// The folder of a program in portable mode, with its <see cref="SettingsLocation.PortableMarker"/>, or
    /// null in every other mode.
    /// </summary>
    public string? PortableFolder { get; init; }

    /// <summary>The interval unless the user chooses otherwise.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(1);

    /// <summary>Below <c>Workers.CloseBound</c>, so that a lock at the end of the program is done in time.</summary>
    public static readonly TimeSpan DefaultLockLimit = TimeSpan.FromSeconds(4);

    /// <summary>The default for a settings folder; in portable mode it is that of the program.</summary>
    /// <param name="location">The settings folder.</param>
    public static RecoverySettings Default(SettingsLocation location) =>
        new(Path.Combine(location.Folder, "recovery"), DefaultInterval, DefaultLockLimit)
        {
            PortableFolder = location.Mode == SettingsMode.Portable ? location.Folder : null,
        };
}
