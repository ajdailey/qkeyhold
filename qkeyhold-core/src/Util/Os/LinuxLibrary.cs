using System.Runtime.InteropServices;
using QKeyhold.Core.IO;

namespace QKeyhold.Core.Util.Os;

/// <summary>
/// Linux: loads a library of the program ahead of one of the system that has the same functions. A library is
/// connected to what it calls at the first call, and then to the first function of that name in the process,
/// its own included: with two versions in one process each would work on the data of the other.
/// </summary>
internal static class LinuxLibrary
{
    /// <summary>RTLD_NOW: connect everything at once. The library stays hidden from the others.</summary>
    private const int _now = 2;

    /// <summary>Loads the first file of this name. It stays loaded, and a later load gives the same.</summary>
    /// <param name="file">The name of the file.</param>
    /// <param name="folders">Where the program has its libraries.</param>
    /// <param name="os">Tells which names are plain ones.</param>
    /// <returns>Why it was not loaded, or null.</returns>
    internal static string? Load(string file, IEnumerable<string> folders, OsTraits os)
    {
        var reason = "no folder is known";
        try
        {
            foreach (var folder in folders)
            {
                try
                {
                    if (Open(UnixCalls.Name(SafePath.Child(folder, file, os)), _now) != 0)
                    {
                        return null;
                    }
                    reason = Marshal.PtrToStringUTF8(Error()) ?? "no reason given";
                }
                catch (Exception e) when (e is IOException or ArgumentException)
                {
                    reason = e.Message;
                }
            }
        }
        catch (DllNotFoundException)
        {
            return "the system has no libdl.so.2";
        }
        return reason;
    }

    /// <summary>The folders in which .NET looks for the libraries of the program.</summary>
    internal static IEnumerable<string> Folders() =>
        (AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(AppContext.BaseDirectory);

    [DllImport("libdl.so.2", EntryPoint = "dlopen")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint Open(byte[] path, int how);

    [DllImport("libdl.so.2", EntryPoint = "dlerror")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint Error();
}
