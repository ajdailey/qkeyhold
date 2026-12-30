using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace QKeyhold.Core.Util.Os;

/// <summary>
/// Windows access lists. What the program creates gets a list of its own, so it does not depend on
/// the folder it is in. A move within a drive keeps the list.
/// </summary>
[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Only WindowsTraits calls this class."
)]
internal static class WindowsAccess
{
    /// <summary>The volume keeps and enforces access lists.</summary>
    private const uint _persistentLists = 0x8;

    private const int _longestPath = 32768;

    private static readonly Lazy<string> _account = new(() =>
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User!.Value;
    });

    /// <summary>
    /// Describes a list in Windows' text form: nothing is inherited (<c>P</c>), and the system, the
    /// administrators and the account have full access. A folder passes the list on.
    /// </summary>
    /// <param name="account">The account's security identifier.</param>
    /// <param name="isFolder">True for a folder.</param>
    internal static string OwnerOnly(string account, bool isFolder)
    {
        var passedOn = isFolder ? "OICI" : "";
        return "D:P"
            + string.Concat(
                new[] { "SY", "BA", account }.Select(who => $"(A;{passedOn};FA;;;{who})")
            );
    }

    /// <summary>Creates a folder and its missing parents; an existing one keeps its list.</summary>
    internal static void CreateFolder(string path)
    {
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(
            OwnerOnly(_account.Value, isFolder: true),
            AccessControlSections.Access
        );
        security.CreateDirectory(path);
    }

    /// <summary>Opens a file; only one it creates gets the list.</summary>
    internal static FileStream Open(string path, FileStreamOptions options)
    {
        var security = new FileSecurity();
        security.SetSecurityDescriptorSddlForm(
            OwnerOnly(_account.Value, isFolder: false),
            AccessControlSections.Access
        );
        var appends = options.Mode == FileMode.Append;
        var stream = new FileInfo(path).Create(
            appends ? FileMode.OpenOrCreate : options.Mode,
            options.Access switch
            {
                FileAccess.Read => FileSystemRights.Read,
                FileAccess.Write => FileSystemRights.Write,
                _ => FileSystemRights.Read | FileSystemRights.Write,
            },
            options.Share,
            // This call refuses 0; 1 turns the buffer off too.
            Math.Max(1, options.BufferSize),
            options.Options,
            security
        );
        try
        {
            if (appends)
            {
                // The call opens the file at its start in this mode too.
                stream.Seek(0, SeekOrigin.End);
            }
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Gives a folder the list of one the program creates, unless it has that already.</summary>
    internal static void MakeOwnerOnly(string path)
    {
        var folder = new DirectoryInfo(path);
        var wanted = OwnerOnly(_account.Value, isFolder: true);
        var security = new DirectorySecurity();
        security.SetSecurityDescriptorSddlForm(wanted, AccessControlSections.Access);
        var now = folder.GetAccessControl(AccessControlSections.Access);
        if (Text(now) != Text(security))
        {
            folder.SetAccessControl(security);
        }
    }

    /// <summary>
    /// Gives a file the access list of another one. Rights the source inherited stay inherited only when
    /// the folder passes on the same ones: a file that was moved keeps those of its earlier folder.
    /// </summary>
    internal static void Copy(string source, string target)
    {
        var list = new FileInfo(source).GetAccessControl(AccessControlSections.Access);
        var security = new FileSecurity();
        security.SetSecurityDescriptorSddlForm(Text(list), AccessControlSections.Access);
        if (!list.AreAccessRulesProtected && !IsInheritedFrom(Path.GetDirectoryName(target)!, list))
        {
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        }
        new FileInfo(target).SetAccessControl(security);
    }

    /// <summary>
    /// Compares by account, rights and kind. An entry in a general form, such as that for the creator, does
    /// not match what became of it in the file; then the list is copied, which gives the same rights.
    /// </summary>
    private static bool IsInheritedFrom(string folder, FileSecurity file)
    {
        var passedOn = new DirectoryInfo(folder)
            .GetAccessControl(AccessControlSections.Access)
            .GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(rule => rule.InheritanceFlags.HasFlag(InheritanceFlags.ObjectInherit));
        var inherited = file.GetAccessRules(false, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>();
        return passedOn.Select(Key).ToHashSet().SetEquals(inherited.Select(Key));

        static (string, FileSystemRights, AccessControlType) Key(FileSystemAccessRule rule) =>
            (rule.IdentityReference.Value, rule.FileSystemRights, rule.AccessControlType);
    }

    private static string Text(FileSystemSecurity security) =>
        security.GetSecurityDescriptorSddlForm(AccessControlSections.Access);

    /// <summary>
    /// The path Windows has for a file or folder: long names, the case of the drive, and the place a
    /// substituted or mapped drive letter leads to.
    /// </summary>
    internal static string? RealName(string path)
    {
        using var handle = OpenName(path);
        if (handle.IsInvalid)
        {
            throw new IOException("The path cannot be opened.");
        }
        var name = new char[_longestPath];
        var length = GetFinalPathNameByHandle(handle, name, name.Length, 0);
        if (length == 0 || length >= name.Length)
        {
            return null;
        }
        var text = new string(name, 0, (int)length);
        return text.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + text[8..]
            : text.StartsWith(@"\\?\", StringComparison.Ordinal) ? text[4..]
            : null;
    }

    /// <summary>
    /// The serial number of the volume and the number of the folder on it, null without a folder, or empty when it cannot be asked. The number is left out
    /// when the drive gives another one at the second question.
    /// </summary>
    internal static string? FolderId(string path) =>
        (NumbersOf(path), NumbersOf(path)) is ({ } one, { } two) && one.Volume == two.Volume
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{one.Volume}:{(one == two ? one.Folder : null)}"
            )
        : Directory.Exists(path) ? ""
        : null;

    /// <summary>
    /// The serial number of the volume and the number of the file on it, null without a file, or empty when
    /// it cannot be asked or the drive gives another number at the second question.
    /// </summary>
    internal static string? FileId(string path) =>
        (NumbersOf(path), NumbersOf(path)) is ({ } one, { } two) && one == two
            ? string.Create(CultureInfo.InvariantCulture, $"{one.Volume}:{one.Folder}")
        : File.Exists(path) ? ""
        : null;

    private static (uint Volume, ulong Folder)? NumbersOf(string path)
    {
        using var handle = OpenName(path);
        // The structure is 13 numbers: the volume at 7, the file at 11 and 12.
        var about = new uint[13];
        return !handle.IsInvalid && GetFileInformationByHandle(handle, about)
            ? (about[7], ((ulong)about[11] << 32) | about[12])
            : null;
    }

    /// <summary>Opens the name of a file or folder, which holds nobody up.</summary>
    private static SafeFileHandle OpenName(string path)
    {
        const uint folderToo = 0x02000000;
        const uint openExisting = 3;
        return CreateFile(
            path,
            0,
            FileShare.ReadWrite | FileShare.Delete,
            0,
            openExisting,
            folderToo,
            0
        );
    }

    /// <summary>Whether an open file is one or a folder, and not a pipe, a socket or a device.</summary>
    internal static bool IsOnDisk(SafeFileHandle file)
    {
        const uint disk = 1;
        return GetFileType(file) == disk;
    }

    /// <summary>Whether an open file is <c>NUL</c>. False when the system does not say.</summary>
    internal static bool IsNullDevice(SafeFileHandle file)
    {
        const int deviceInformation = 4;
        const uint nullDevice = 0x15;
        // The type of the device, then its characteristics.
        var device = new uint[2];
        return QueryVolume(
                file,
                new nint[2],
                device,
                device.Length * sizeof(uint),
                deviceInformation
            ) == 0
            && device[0] == nullDevice;
    }

    /// <summary>
    /// Asks the volume of a folder, or of the nearest parent that exists. True when it does not
    /// answer, as nothing is known against it.
    /// </summary>
    internal static bool IsStored(string folder)
    {
        var existing = folder;
        while (!Directory.Exists(existing) && Path.GetDirectoryName(existing) is { } parent)
        {
            existing = parent;
        }
        var volume = new char[_longestPath];
        return !GetVolumePathName(existing, volume, volume.Length)
            || !GetVolumeInformation(
                new string(volume, 0, Array.IndexOf(volume, '\0')),
                0,
                0,
                0,
                0,
                out var flags,
                0,
                0
            )
            || (flags & _persistentLists) != 0;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFile(
        string path,
        uint access,
        FileShare share,
        nint security,
        uint mode,
        uint flags,
        nint template
    );

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, [Out] uint[] about);

    [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandle(
        SafeFileHandle file,
        [Out] char[] path,
        int length,
        uint flags
    );

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFileType(SafeFileHandle file);

    /// <summary>The second value gets the status and the count of bytes, each as wide as an address.</summary>
    [DllImport("ntdll.dll", EntryPoint = "NtQueryVolumeInformationFile")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int QueryVolume(
        SafeFileHandle file,
        [Out] nint[] result,
        [Out] uint[] information,
        int length,
        int kind
    );

    [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumePathName(
        string path,
        [Out] char[] volume,
        int volumeLength
    );

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeInformation(
        string volume,
        nint name,
        int nameLength,
        nint serialNumber,
        nint longestName,
        out uint flags,
        nint fileSystem,
        int fileSystemLength
    );
}
