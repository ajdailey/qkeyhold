using System.Runtime.InteropServices;

namespace QKeyhold.Ui.Platform;

/// <summary>macOS: calls into the Objective-C runtime.</summary>
internal static class ObjectiveC
{
    /// <summary>It has the classes. The program can look for them before the toolkit has loaded it.</summary>
    private const string _appKit = "/System/Library/Frameworks/AppKit.framework/AppKit";

    private const string _objc = "/usr/lib/libobjc.A.dylib";

    /// <summary>Loads the classes for windows. A failure shows in them, which are 0 then.</summary>
    internal static void LoadAppKit() => _ = NativeLibrary.TryLoad(_appKit, out _);

    /// <summary>Calls a method without arguments. A target of 0 gives 0.</summary>
    internal static nint Call(nint target, string selector) => Send(target, Name(selector));

    /// <summary>Makes a string, which the pool of the thread frees.</summary>
    internal static nint Text(string text)
    {
        var bytes = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            return Send(objc_getClass("NSString"), Name("stringWithUTF8String:"), bytes);
        }
        finally
        {
            Marshal.FreeCoTaskMem(bytes);
        }
    }

    /// <summary>Returns the selector of a name.</summary>
    internal static nint Name(string selector) => sel_registerName(selector);

    [DllImport(_objc, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern nint objc_getClass([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport(_objc, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern nint sel_registerName([MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport(_objc, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern nint objc_allocateClassPair(
        nint parent,
        [MarshalAs(UnmanagedType.LPStr)] string name,
        nint extra
    );

    [DllImport(_objc)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern void objc_registerClassPair(nint made);

    [DllImport(_objc, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool class_addMethod(
        nint type,
        nint selector,
        nint code,
        [MarshalAs(UnmanagedType.LPStr)] string types
    );

    // One signature for each number of arguments: the function of the system takes what its target takes.
    [DllImport(_objc, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern nint Send(nint target, nint selector);

    [DllImport(_objc, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern nint Send(nint target, nint selector, nint first);

    [DllImport(_objc, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern nint Send(nint target, nint selector, nint first, nint second);

    [DllImport(_objc, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern nint Send(
        nint target,
        nint selector,
        nint first,
        nint second,
        nint third,
        nint fourth
    );

    [DllImport(_objc, EntryPoint = "objc_msgSend")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static extern nint Send(
        nint target,
        nint selector,
        nint first,
        nint second,
        nint third,
        nint fourth,
        nint fifth
    );
}
