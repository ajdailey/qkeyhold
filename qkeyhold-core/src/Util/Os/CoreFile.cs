using System.Runtime.InteropServices;

namespace QKeyhold.Core.Util.Os;

/// <summary>Linux and macOS: the copy of the memory the system writes when a program crashes.</summary>
internal static class CoreFile
{
    /// <summary>RLIMIT_CORE.</summary>
    private const int _core = 4;

    /// <summary>
    /// Limits its size for this process. The most it can be raised to stays, so that a program started from here
    /// can raise its own.
    /// </summary>
    /// <param name="bytes">The size.</param>
    /// <returns>Why the system refused, or null.</returns>
    internal static string? Limit(ulong bytes)
    {
        if (UnixCalls.GetLimit(_core, out var limit) != 0)
        {
            return $"error {Marshal.GetLastPInvokeError()}";
        }
        limit.Current = Math.Min(bytes, limit.Most);
        return UnixCalls.SetLimit(_core, in limit) == 0
            ? null
            : $"error {Marshal.GetLastPInvokeError()}";
    }
}
