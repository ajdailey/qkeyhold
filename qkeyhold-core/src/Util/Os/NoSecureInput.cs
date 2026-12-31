namespace QKeyhold.Core.Util.Os;

/// <summary>Windows and Linux: the system has no such switch.</summary>
internal sealed class NoSecureInput : ISecureInput
{
    /// <inheritdoc/>
    public bool Exists => false;

    /// <inheritdoc/>
    public int Enable() => 0;

    /// <inheritdoc/>
    public int Disable() => 0;
}
