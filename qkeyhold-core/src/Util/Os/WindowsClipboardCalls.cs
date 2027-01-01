using System.Runtime.InteropServices;

namespace QKeyhold.Core.Util.Os;

/// <summary>The calls of <c>user32.dll</c>.</summary>
internal sealed class WindowsClipboardCalls : IWindowsClipboardCalls
{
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
    public bool Open() => OpenClipboard(0);

    /// <inheritdoc/>
    public bool Empty() => EmptyClipboard();

    /// <inheritdoc/>
    public void Close() => CloseClipboard();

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
    private static extern bool OpenClipboard(nint window);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();
}
