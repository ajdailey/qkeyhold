namespace QKeyhold.App.Config;

/// <summary>When QKeyhold locks the databases and clears the clipboard by itself.</summary>
/// <param name="IdleMinutes">
/// <c>lock.idle-minutes</c>: the time without a key or the mouse in its windows until it locks; 0 for never.
/// </param>
/// <param name="LocksOnSleep"><c>lock.on-sleep</c>: lock when the computer goes to sleep.</param>
/// <param name="LocksWithSession">
/// <c>lock.with-session</c>: lock when the session of the user is locked or switched.
/// </param>
/// <param name="ClearSeconds">
/// <c>clipboard.clear-seconds</c>: the time until a copied value is cleared; 0 for only at a lock or the exit.
/// </param>
public sealed record PrivacySettings(
    int IdleMinutes = 10,
    bool LocksOnSleep = true,
    bool LocksWithSession = true,
    int ClearSeconds = 15
)
{
    /// <summary>The longest <see cref="IdleMinutes"/>: a day.</summary>
    public const int MostMinutes = 24 * 60;

    /// <summary>The longest <see cref="ClearSeconds"/>: an hour.</summary>
    public const int MostSeconds = 60 * 60;
}
