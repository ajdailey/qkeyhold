using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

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
