using System.Globalization;
using System.Runtime.InteropServices;

namespace QKeyhold.Core.Util.Os;

/// <summary>The calls of Linux.</summary>
internal class LinuxFile : UnixFile
{
    /// <summary>The most Linux keeps in one attribute.</summary>
    private const int _longestList = 1 << 16;

    /// <summary>The folder a relative path starts from; every path here is a full one.</summary>
    private const int _currentFolder = -100;

    private static readonly byte[] _list = "system.posix_acl_access\0"u8.ToArray();

    private protected override int OpenFlags => 0x80000 | 0x800 | 0x100;

    private protected override int NameOnly => 0x200000;

    /// <summary>
    /// By <c>statx</c>, whose structure is the same on every processor: the group is a number at 24, the
    /// mode one of 16 bits at 28, the node at 32, the length at 40 and the device at 136. A device has its own
    /// number in two fields at 128 and 132.
    /// </summary>
    private protected override UnixStatus? StatusOf(int number)
    {
        const int emptyPath = 0x1000;
        // Kind, mode, group, node and length.
        const uint wanted = 0x313;
        var status = new byte[256];
        return StatX(number, [0], emptyPath, wanted, status) < 0
            ? null
            : new UnixStatus(
                BitConverter.ToUInt16(status, 28),
                BitConverter.ToInt32(status, 24),
                BitConverter.ToInt64(status, 136),
                BitConverter.ToInt64(status, 32),
                BitConverter.ToInt64(status, 40),
                (BitConverter.ToUInt32(status, 128), BitConverter.ToUInt32(status, 132)) == (1, 3)
            );
    }

    private protected override bool CopyList(int source, int target)
    {
        var list = new byte[_longestList];
        var length = GetAttribute(source, _list, list, list.Length);
        if (length >= 0 && SetAttribute(target, _list, list, length, 0) == 0)
        {
            return true;
        }
        var hasNone =
            length < 0
            && Marshal.GetLastPInvokeError()
                is UnixCalls.LinuxNoAttribute
                    or UnixCalls.LinuxNoSupport;
        RemoveList(target);
        return hasNone;
    }

    private protected override void RemoveList(int number)
    {
        if (
            RemoveAttribute(number, _list) < 0
            && Marshal.GetLastPInvokeError()
                is not (UnixCalls.LinuxNoAttribute or UnixCalls.LinuxNoSupport)
        )
        {
            throw UnixCalls.Failure();
        }
    }

    private protected override bool? Rename(byte[] source, byte[] target)
    {
        const uint replaceNothing = 1;
        try
        {
            if (RenameAt(_currentFolder, source, _currentFolder, target, replaceNothing) == 0)
            {
                return true;
            }
        }
        catch (EntryPointNotFoundException)
        {
            // An old C library.
            return null;
        }
        return
            Marshal.GetLastPInvokeError()
                is UnixCalls.NotKnown
                    or UnixCalls.LinuxNoCall
                    or UnixCalls.LinuxNoSupport
            ? null
            : throw UnixCalls.Failure();
    }

    /// <summary>
    /// The link the system has for an open file. On a drive that ignores case it can have the name as it
    /// was written, because Linux keeps that one.
    /// </summary>
    internal override string? RealName(string path)
    {
        using var handle = OpenHandle(path, NameOnly);
        // A number of ours, so no name can lead to another place.
        var link =
            "/proc/self/fd/" + UnixCalls.Number(handle).ToString(CultureInfo.InvariantCulture);
        var name = new FileInfo(link).LinkTarget;
        // A file that was deleted or replaced meanwhile has another name there.
        return name is not null && name.StartsWith('/') && Path.Exists(name) ? name : null;
    }

    [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RenameAt(
        int sourceFolder,
        byte[] source,
        int targetFolder,
        byte[] target,
        uint flags
    );

    [DllImport("libc", EntryPoint = "fgetxattr", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern nint GetAttribute(int number, byte[] name, [Out] byte[] value, nint size);

    [DllImport("libc", EntryPoint = "fsetxattr", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int SetAttribute(
        int number,
        byte[] name,
        byte[] value,
        nint size,
        int flags
    );

    [DllImport("libc", EntryPoint = "fremovexattr", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int RemoveAttribute(int number, byte[] name);

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int StatX(
        int folder,
        byte[] path,
        int flags,
        uint mask,
        [Out] byte[] status
    );
}
