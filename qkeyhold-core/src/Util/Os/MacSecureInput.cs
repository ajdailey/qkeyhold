using System.Runtime.InteropServices;

namespace QKeyhold.Core.Util.Os;

/// <summary>
/// macOS: secure event input. While it is on, only the program with the keyboard focus gets the
/// keys. The system turns it off when the program crashes. Not thread safe.
/// </summary>
internal sealed class MacSecureInput : ISecureInput
{
    private const string _carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    /// <inheritdoc/>
    public bool Exists => true;

    /// <inheritdoc/>
    public int Enable() => EnableSecureEventInput();

    /// <inheritdoc/>
    public int Disable() => DisableSecureEventInput();

    [DllImport(_carbon)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int EnableSecureEventInput();

    [DllImport(_carbon)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DisableSecureEventInput();
}
