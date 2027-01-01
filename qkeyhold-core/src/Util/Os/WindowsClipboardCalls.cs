using System.Runtime.InteropServices;

namespace QKeyhold.Core.Util.Os;

/// <summary>The calls of <c>user32.dll</c>. Open, empty and close on one thread.</summary>
internal sealed class WindowsClipboardCalls : IWindowsClipboardCalls
{
    /// <summary>The window that has the clipboard open, or null.</summary>
    private WindowsMessageWindow? _window;

    /// <inheritdoc/>
    public int Error => Marshal.GetLastPInvokeError();

    /// <inheritdoc/>
    public uint Register(string format) => RegisterClipboardFormat(format);

    /// <inheritdoc/>
    public nint Owner() => GetClipboardOwner();

    /// <inheritdoc/>
    public int ProcessOf(nint window) =>
        GetWindowThreadProcessId(window, out var process) == 0 ? 0 : (int)process;

    /// <inheritdoc/>
    public bool Has(uint format) => IsClipboardFormatAvailable(format);

    /// <inheritdoc/>
    /// <remarks>
    /// Without a window, a program that opens it without one too would get in meanwhile. The window is new each
    /// time, as only its own thread can destroy it.
    /// </remarks>
    public bool Open()
    {
        var window = WindowsMessageWindow.Create();
        if (!window.IsInvalid && OpenClipboard(window))
        {
            _window = window;
            return true;
        }
        // The dispose keeps the error.
        window.Dispose();
        return false;
    }

    /// <inheritdoc/>
    public bool Empty() => EmptyClipboard();

    /// <inheritdoc/>
    public void Close()
    {
        CloseClipboard();
        // An emptied clipboard belongs to the window, and to none from here on.
        _window?.Dispose();
        _window = null;
    }

    [DllImport(
        "user32.dll",
        EntryPoint = "RegisterClipboardFormatW",
        CharSet = CharSet.Unicode,
        SetLastError = true
    )]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GetClipboardOwner();

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(WindowsMessageWindow window);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();
}
