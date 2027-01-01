using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace QKeyhold.Core.Util.Os;

/// <summary>
/// A window of Windows that is never shown and only gets messages. Only the thread that made it can destroy it,
/// so dispose it there. If it still owns the clipboard then, the clipboard has no owner afterwards.
/// </summary>
internal sealed class WindowsMessageWindow() : SafeHandleZeroOrMinusOneIsInvalid(ownsHandle: true)
{
    /// <summary>The parent of a window that only gets messages.</summary>
    private const nint _messagesOnly = -3;

    /// <summary>Makes one. After a failure it is invalid, and the last error says why.</summary>
    internal static WindowsMessageWindow Create() =>
        // A class of the system: its code answers the messages, none of ours.
        CreateWindow(0, "STATIC", null, 0, 0, 0, 0, 0, _messagesOnly, 0, 0, 0);

    /// <inheritdoc/>
    protected override bool ReleaseHandle() => DestroyWindow(handle);

    [DllImport(
        "user32.dll",
        EntryPoint = "CreateWindowExW",
        CharSet = CharSet.Unicode,
        SetLastError = true
    )]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern WindowsMessageWindow CreateWindow(
        uint extendedStyle,
        string type,
        string? title,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint module,
        nint parameter
    );

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);
}
