namespace QKeyhold.Core.IO;

/// <summary>A path leads to a pipe, a socket or a device. Another try does not help.</summary>
/// <param name="isNullDevice">See <see cref="IsNullDevice"/>.</param>
public sealed class NotAFileException(bool isNullDevice = false)
    : IOException("The path leads to a pipe, a socket or a device, not a file.")
{
    /// <summary>
    /// Whether it is the null device, <c>/dev/null</c> or <c>NUL</c>, which is always empty and keeps nothing.
    /// Told from the open file, so a link to it counts too.
    /// </summary>
    public bool IsNullDevice { get; } = isNullDevice;
}
