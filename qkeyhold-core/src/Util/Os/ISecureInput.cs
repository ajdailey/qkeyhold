namespace QKeyhold.Core.Util.Os;

/// <summary>
/// The system's switch that keeps typed keys from other programs. The system counts the calls, so
/// only <see cref="SecureKeyboard"/> makes them.
/// </summary>
public interface ISecureInput
{
    /// <summary>False where the system has no such switch.</summary>
    bool Exists { get; }

    /// <summary>Turns it on.</summary>
    /// <returns>0, or the system's error number.</returns>
    int Enable();

    /// <summary>Takes back one <see cref="Enable"/>.</summary>
    /// <returns>0, or the system's error number.</returns>
    int Disable();
}
