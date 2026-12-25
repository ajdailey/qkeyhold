namespace QKeyhold.Core.Config;

/// <summary>The rule that chose the settings folder.</summary>
public enum SettingsMode
{
    /// <summary>The user's own folder.</summary>
    User,

    /// <summary>The installation folder, because it holds the portable marker.</summary>
    Portable,

    /// <summary>The folder given with <c>--settings</c>.</summary>
    Requested,
}
