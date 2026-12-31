using System.Runtime.InteropServices;
using System.Text;

namespace QKeyhold.Core.Util.Os;

/// <summary>The calls of macOS.</summary>
internal sealed class MacFile : UnixFile
{
    private const int _longestPath = 1024;

    private protected override int OpenFlags => 0x1000000 | 0x4 | 0x20000;

    private protected override int NameOnly => 0x8000;

    /// <summary>
    /// By <c>fstat</c>, on both processors: the device is a number at 0, the mode one of 16 bits
    /// at 4, the node at 8, the group at 20, the own number of a device at 24 and the length at 96.
    /// </summary>
    private protected override UnixStatus? StatusOf(int number)
    {
        var status = new byte[256];
        var result =
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? StatusOnIntel(number, status)
                : StatusOnArm(number, status);
        return result < 0
            ? null
            : new UnixStatus(
                BitConverter.ToUInt16(status, 4),
                BitConverter.ToInt32(status, 20),
                BitConverter.ToInt32(status, 0),
                BitConverter.ToInt64(status, 8),
                BitConverter.ToInt64(status, 96),
                BitConverter.ToUInt32(status, 24) == 0x03000002
            );
    }

    private protected override bool CopyList(int source, int target)
    {
        var list = GetList(source);
        if (list == 0)
        {
            var hasNone =
                Marshal.GetLastPInvokeError() is UnixCalls.NoFile or UnixCalls.MacNoSupport;
            RemoveList(target);
            return hasNone;
        }
        try
        {
            if (SetList(target, list) == 0)
            {
                return true;
            }
        }
        finally
        {
            _ = Free(list);
        }
        RemoveList(target);
        return false;
    }

    /// <summary>Removes the list of a file or folder that was just created.</summary>
    internal void RemoveList(string path)
    {
        using var handle = OpenHandle(path);
        RemoveList(UnixCalls.Number(handle));
    }

    /// <summary>Sets a list without entries, which gives and denies nothing.</summary>
    /// <param name="number">The open file.</param>
    private protected override void RemoveList(int number)
    {
        var list = CreateList(0);
        if (list == 0)
        {
            throw UnixCalls.Failure();
        }
        try
        {
            if (
                SetList(number, list) < 0
                && Marshal.GetLastPInvokeError() is not UnixCalls.MacNoSupport
            )
            {
                throw UnixCalls.Failure();
            }
        }
        finally
        {
            _ = Free(list);
        }
    }

    private protected override bool? Rename(byte[] source, byte[] target)
    {
        const uint replaceNothing = 4;
        return RenameExclusively(source, target, replaceNothing) == 0 ? true
            : Marshal.GetLastPInvokeError()
                is UnixCalls.NotKnown
                    or UnixCalls.MacNoSupport
                    or UnixCalls.MacNoOperation
                ? null
            : throw UnixCalls.Failure();
    }

    /// <summary>With the case and the Unicode form the drive has.</summary>
    /// <param name="path">The path.</param>
    internal override string? RealName(string path)
    {
        const int getPath = 50;
        using var handle = OpenHandle(path, NameOnly);
        var number = UnixCalls.Number(handle);
        var name = new byte[_longestPath];
        var result =
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? ControlOnIntel(number, getPath, name)
                : ControlOnArm(number, getPath, 0, 0, 0, 0, 0, 0, name);
        return result < 0
            ? null
            : Encoding.UTF8.GetString(name.AsSpan(0, Array.IndexOf(name, (byte)0)));
    }

    /// <summary>
    /// What the system says about a name, a link itself included, which opens nothing. The structure is the
    /// one of <see cref="StatusOf"/>.
    /// </summary>
    /// <returns>Null when nothing has the name.</returns>
    /// <exception cref="IOException">The system does not tell.</exception>
    /// <exception cref="UnauthorizedAccessException">The account may not look into the folder.</exception>
    internal static byte[]? StatusOfName(string path)
    {
        var (name, status) = (UnixCalls.Name(path), new byte[256]);
        var result =
            RuntimeInformation.ProcessArchitecture == Architecture.X64
                ? StatusOfNameOnIntel(name, status)
                : StatusOfNameOnArm(name, status);
        return result == 0 ? status
            : Marshal.GetLastPInvokeError() is UnixCalls.NoFile or UnixCalls.NoFolder ? null
            : throw UnixCalls.Failure();
    }

    /// <summary>Whether the content of a file, or the list of a folder, is only in the cloud.</summary>
    /// <param name="status">What <see cref="StatusOfName"/> gives; the flags are a number at 116.</param>
    internal static bool IsAbsent(byte[] status)
    {
        const uint withoutData = 0x40000000;
        return (BitConverter.ToUInt32(status, 116) & withoutData) != 0;
    }

    [DllImport("libc", EntryPoint = "lstat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatusOfNameOnArm(byte[] path, [Out] byte[] status);

    [DllImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatusOfNameOnIntel(byte[] path, [Out] byte[] status);

    /// <summary>
    /// The mounts as <see cref="MacMounts.Read"/> takes them, from the memory of the kernel. No mount is asked
    /// for news, which one whose computer is gone would not answer.
    /// </summary>
    /// <exception cref="IOException">The system does not tell, or there are too many.</exception>
    internal static ReadOnlySpan<byte> Mounts()
    {
        const int withoutAsking = 2;
        const int most = 1 << 13;
        // A full list can be cut, as mounts come at any time.
        for (var room = 1 << 6; room <= most; room *= 2)
        {
            var list = new byte[room * MacMounts.Size];
            var count =
                RuntimeInformation.ProcessArchitecture == Architecture.X64
                    ? MountsOnIntel(list, list.Length, withoutAsking)
                    : MountsOnArm(list, list.Length, withoutAsking);
            if (count < 0)
            {
                throw UnixCalls.Failure();
            }
            if (count < room)
            {
                return list.AsSpan(0, count * MacMounts.Size);
            }
        }
        throw new IOException("Too many mounts.");
    }

    [DllImport("libc", EntryPoint = "getfsstat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MountsOnArm([Out] byte[] list, int length, int flags);

    [DllImport("libc", EntryPoint = "getfsstat$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int MountsOnIntel([Out] byte[] list, int length, int flags);

    [DllImport("libc", EntryPoint = "renamex_np", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RenameExclusively(byte[] source, byte[] target, uint flags);

    [DllImport("libc", EntryPoint = "acl_get_fd", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint GetList(int number);

    [DllImport("libc", EntryPoint = "acl_set_fd", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int SetList(int number, nint list);

    [DllImport("libc", EntryPoint = "acl_init", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint CreateList(int entries);

    [DllImport("libc", EntryPoint = "acl_free", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Free(nint list);

    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatusOnArm(int number, [Out] byte[] status);

    [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatusOnIntel(int number, [Out] byte[] status);

    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int ControlOnIntel(int number, int command, [Out] byte[] value);

    /// <summary>
    /// The value of a call with variable arguments is on the stack there, which the ninth argument is
    /// after eight in registers.
    /// </summary>
    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int ControlOnArm(
        nint number,
        nint command,
        nint third,
        nint fourth,
        nint fifth,
        nint sixth,
        nint seventh,
        nint eighth,
        [Out] byte[] value
    );
}
