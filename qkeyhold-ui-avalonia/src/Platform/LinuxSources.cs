using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// Knows which parts of a Linux desktop answer, and tells once what is missing and once when it is back. Any
/// thread may use it.
/// </summary>
/// <param name="missing">Takes a change and why the system does not tell of it, or null when it does again.</param>
internal sealed class LinuxSources(Action<DesktopChange, string?> missing)
{
    private readonly Lock _gate = new();
    private readonly HashSet<DesktopChange> _told = [];

    /// <summary>Whether logind tells of the sleep; null until it was asked.</summary>
    internal bool? Sleep
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }
        set => Change(() => field = value);
    }

    /// <summary>Whether logind tells of the session.</summary>
    internal bool? Session
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }
        set => Change(() => field = value);
    }

    /// <summary>Whether there is a screen saver.</summary>
    internal bool? Saver
    {
        get
        {
            lock (_gate)
            {
                return field;
            }
        }
        set => Change(() => field = value);
    }

    private void Change(Action set)
    {
        lock (_gate)
        {
            set();
            Tell(DesktopChange.Sleeps, Sleep, "logind does not answer");
            // One of the two is enough, and one that was not asked yet can be it.
            bool? hasLock =
                Session == true || Saver == true ? true
                : Session is null || Saver is null ? null
                : false;
            Tell(DesktopChange.Locks, hasLock, "neither logind nor a screen saver answers");
        }
    }

    private void Tell(DesktopChange change, bool? isThere, string why)
    {
        if (isThere == false && _told.Add(change))
        {
            missing(change, why);
        }
        else if (isThere == true && _told.Remove(change))
        {
            missing(change, null);
        }
    }
}
