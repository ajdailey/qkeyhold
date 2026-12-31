using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Stands for a content while one plan is made. The key of the digest is random and cleared with the plan,
/// so a mark says nothing afterwards.
/// </summary>
internal readonly record struct ContentMark(ulong A, ulong B, ulong C, ulong D);

/// <summary>Tells the versions of an entry apart.</summary>
/// <param name="Known">The content without what this program does not know.</param>
/// <param name="Unknown">What it does not know; the default for nothing.</param>
/// <param name="Modified">When it changed.</param>
internal readonly record struct VersionMark(
    ContentMark Known,
    ContentMark Unknown,
    DateTime? Modified
)
{
    /// <summary>
    /// Whether nothing is lost with the other one: it has the same content, or lacks only what this program
    /// does not know. Other programs drop that when they save.
    /// </summary>
    internal bool Covers(VersionMark other) =>
        Known == other.Known && (Unknown == other.Unknown || other.Unknown == default);

    /// <summary>
    /// Starts at random in each process. That of the compiler only adds the code of the time, which whoever made
    /// the file chose: many could share one place in a table.
    /// </summary>
    public override int GetHashCode() => HashCode.Combine(Known, Unknown, Modified);
}

/// <summary>A version of an entry with its mark.</summary>
internal readonly record struct MarkedVersion(KdbxEntry Entry, VersionMark Mark);

/// <summary>Times as a merge compares them: in whole seconds, all that every version of the format has.</summary>
internal static class MergeTime
{
    internal static DateTime? Seconds(DateTime? time) =>
        time is { } known
            ? new(known.Ticks - (known.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc)
            : null;

    /// <summary>Compares two times. A missing one comes before all others.</summary>
    internal static int Compare(DateTime? one, DateTime? other) =>
        Nullable.Compare(Seconds(one), Seconds(other));

    /// <summary>The later of two times, or the one that is known.</summary>
    internal static DateTime? Latest(DateTime? one, DateTime? other) =>
        Compare(one, other) >= 0 ? one : other;

    /// <summary>When a group or an entry was changed or moved last.</summary>
    internal static DateTime? Action(KdbxTimes? times) =>
        Latest(times?.Modified, times?.LocationChanged);

    /// <summary>
    /// Whether a deletion came after the last action. If one of the times is missing or both are the same,
    /// nobody can tell, and the item stays.
    /// </summary>
    internal static bool IsDeleted(DateTime? deletion, DateTime? action) =>
        action is not null && Compare(deletion, action) > 0;
}
