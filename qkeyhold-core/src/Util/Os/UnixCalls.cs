using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using QKeyhold.Core.IO;

namespace QKeyhold.Core.Util.Os;

/// <summary>The calls Linux and macOS share, with the numbers of their failures.</summary>
internal static class UnixCalls
{
    // The same on both systems unless named after one.
    internal const int NotPermitted = 1;
    internal const int NoFile = 2;
    internal const int Interrupted = 4;
    internal const int DriveFault = 5;
    internal const int NoOtherEnd = 6;
    internal const int LinuxHeld = 11;
    internal const int NoAccess = 13;
    internal const int Busy = 16;
    internal const int IsThere = 17;
    internal const int NoFolder = 20;
    internal const int IsFolder = 21;
    internal const int NotKnown = 22;
    internal const int RunningProgram = 26;
    internal const int MacHeld = 35;
    internal const int LinuxNoCall = 38;
    internal const int MacNoSupport = 45;
    internal const int LinuxNoAttribute = 61;
    internal const int MacReplaced = 70;
    internal const int LinuxNoSupport = 95;
    internal const int MacNoOperation = 102;
    internal const int LinuxReplaced = 116;

    /// <summary>A path as the system takes it.</summary>
    internal static byte[] Name(string path) =>
        path.Contains('\0', StringComparison.Ordinal)
            ? throw new IOException("The path holds a null character.")
            : Encoding.UTF8.GetBytes(path + '\0');

    /// <summary>The number of an open file, for a call while the handle is in use.</summary>
    internal static int Number(SafeFileHandle handle) => (int)handle.DangerousGetHandle();

    /// <summary>The exception .NET has for the failure of the last call, without the path.</summary>
    internal static Exception Failure() => Failure(Marshal.GetLastPInvokeError());

    /// <summary>The exception .NET has for a failure, without the path.</summary>
    internal static Exception Failure(int error) =>
        error switch
        {
            NoFile => new FileNotFoundException("The file does not exist."),
            NoFolder => new DirectoryNotFoundException("The folder does not exist."),
            NotPermitted or NoAccess or IsFolder => new UnauthorizedAccessException(
                "The account may not do this with the file."
            ),
            // What an open of a socket gives, and of a pipe for writing that nobody reads.
            NoOtherEnd or MacNoOperation => new NotAFileException(),
            _ => new IOException("The system refused the file.", error),
        };

    /// <summary>A limit of the process: the one that counts, and the most it can be raised to.</summary>
    internal struct Limit
    {
        internal ulong Current;
        internal ulong Most;
    }

    /// <summary>A time in seconds and nanoseconds.</summary>
    internal struct Time
    {
        internal long Seconds;
        internal long Nanoseconds;
    }

    [DllImport("libc", EntryPoint = "getrlimit", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int GetLimit(int resource, out Limit limit);

    [DllImport("libc", EntryPoint = "setrlimit", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int SetLimit(int resource, in Limit limit);

    [DllImport("libc", EntryPoint = "clock_gettime", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int GetTime(int clock, out Time time);

    /// <summary>Changes the environment that libraries outside .NET read.</summary>
    [DllImport("libc", EntryPoint = "setenv", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int SetVariable(byte[] name, byte[] value, int replaces);

    /// <summary>For <c>UnixFile.OpenHandle</c> only, which adds the numbers every open needs.</summary>
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int OpenFile(byte[] path, int flags);

    [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int LockFile(int number, int operation);

    [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int Flush(int number);

    [DllImport("libc", EntryPoint = "fchown", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int SetOwner(int number, int owner, int group);

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    internal static extern int Link(byte[] existing, byte[] added);
}
