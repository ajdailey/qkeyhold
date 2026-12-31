using System.Diagnostics.CodeAnalysis;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using QKeyhold.Core.IO;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

[SuppressMessage(
    "Interoperability",
    "CA1416:Validate platform compatibility",
    Justification = "Every test but the first is skipped elsewhere."
)]
public sealed class WindowsAccessTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(false, "D:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;FA;;;S-1-5-21-1-2-3-1001)")]
    [InlineData(true, "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FA;;;S-1-5-21-1-2-3-1001)")]
    public void The_list_names_three_accounts_and_inherits_nothing(bool isFolder, string expected)
    {
        var list = WindowsAccess.OwnerOnly("S-1-5-21-1-2-3-1001", isFolder);

        Assert.Equal(expected, list);
        Assert.Equal(3, Regex.Count(list, @"\("));
    }

    [Fact]
    public void On_Windows_a_new_folder_and_its_new_parents_are_the_accounts_own()
    {
        SkipElsewhere();

        OsTraits.Current.CreateOwnerOnlyFolder(_folder.File("a", "b"));

        CheckOwn(new DirectoryInfo(_folder.File("a")).GetAccessControl());
        CheckOwn(new DirectoryInfo(_folder.File("a", "b")).GetAccessControl());
    }

    /// <summary>The user chose the folder, so only what is created in it is ours.</summary>
    [Fact]
    public void On_Windows_a_folder_that_exists_keeps_its_list()
    {
        SkipElsewhere();
        var shared = Shared();
        var before = Text(shared.GetAccessControl());

        AtomicFile.Write(Path.Combine(shared.FullName, "a.conf"), "one", OsTraits.Current);

        Assert.Equal(before, Text(shared.GetAccessControl()));
        CheckOwn(File(shared, "a.conf"));
    }

    /// <summary>The settings name the databases, so a list that lets others read does not stay.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void On_Windows_a_replaced_file_is_the_accounts_own_and_stays_hidden(bool isHidden)
    {
        SkipElsewhere();
        var shared = Shared();
        var path = Path.Combine(shared.FullName, "a.conf");
        System.IO.File.WriteAllText(path, "old");
        if (isHidden)
        {
            System.IO.File.SetAttributes(path, FileAttributes.Hidden);
        }
        var readable = File(shared, "a.conf");
        readable.AddAccessRule(
            new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.WorldSid, null),
                FileSystemRights.Read,
                AccessControlType.Allow
            )
        );
        new FileInfo(path).SetAccessControl(readable);
        Assert.Contains(";WD)", Text(File(shared, "a.conf")), StringComparison.Ordinal);

        AtomicFile.Write(path, "one", OsTraits.Current);
        AtomicFile.Write(path, "two", OsTraits.Current);

        Assert.Equal("two", System.IO.File.ReadAllText(path));
        CheckOwn(File(shared, "a.conf"));
        Assert.Equal(isHidden, System.IO.File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
    }

    /// <summary>The folder decides, also for a file that had a list of its own.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void On_Windows_a_document_has_the_list_of_any_new_file_there(bool replaces)
    {
        SkipElsewhere();
        var shared = Shared();
        System.IO.File.WriteAllText(Path.Combine(shared.FullName, "other"), "");
        var path = Path.Combine(shared.FullName, "a.csv");
        if (replaces)
        {
            AtomicFile.Write(path, "old", OsTraits.Current);
        }

        AtomicFile.WriteWithFolderAccess(
            path,
            stream => stream.WriteByte(1),
            OsTraits.Current,
            TestContext.Current.CancellationToken
        );

        var list = File(shared, "a.csv");
        Assert.False(list.AreAccessRulesProtected);
        Assert.Contains("BU", Text(list), StringComparison.Ordinal);
        Assert.Equal(Text(File(shared, "other")), Text(list));
    }

    [Fact]
    public void On_Windows_logs_stay_the_accounts_own_when_they_roll()
    {
        SkipElsewhere();
        var shared = Shared();
        var log = new LogFile(shared.FullName, OsTraits.Current, maxBytes: 20);
        log.Open();
        try
        {
            log.Write("the first line");
            log.Write("the second line");
        }
        finally
        {
            log.Close();
        }

        CheckOwn(File(shared, "qkeyhold.log"));
        CheckOwn(File(shared, "qkeyhold.log.1"));
    }

    [Fact]
    public void On_Windows_a_crash_file_is_the_accounts_own()
    {
        SkipElsewhere();
        var shared = Shared();

        var path = CrashLog.Write(shared.FullName, OsTraits.Current, "heading", "error");

        CheckOwn(new FileInfo(path!).GetAccessControl());
    }

    /// <summary>A file the user or another program may have made.</summary>
    [Fact]
    public void On_Windows_an_existing_file_that_is_opened_keeps_its_list()
    {
        SkipElsewhere();
        var shared = Shared();
        var path = Path.Combine(shared.FullName, "existing.txt");
        System.IO.File.WriteAllText(path, "old");
        var before = Text(File(shared, "existing.txt"));

        using (
            var file = OsTraits.Current.OpenOwnerOnly(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.OpenOrCreate,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.ReadWrite,
                }
            )
        )
        {
            Assert.Equal('o', file.ReadByte());
        }

        Assert.Equal(before, Text(File(shared, "existing.txt")));
    }

    /// <summary>A save gives the new version the list of the old one, inherited rights included.</summary>
    [Fact]
    public void On_Windows_the_list_of_another_file_is_taken_over()
    {
        SkipElsewhere();
        var shared = Shared();
        var (old, replacement) = (
            Path.Combine(shared.FullName, "old"),
            Path.Combine(shared.FullName, "new")
        );
        System.IO.File.WriteAllText(old, "old");
        var security = File(shared, "old");
        security.AddAccessRule(
            new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null),
                FileSystemRights.Read,
                AccessControlType.Deny
            )
        );
        new FileInfo(old).SetAccessControl(security);
        OsTraits
            .Current.OpenOwnerOnly(
                replacement,
                new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write }
            )
            .Dispose();

        OsTraits.Current.CopyAccess(old, replacement);
        Assert.Equal(Text(File(shared, "old")), Text(File(shared, "new")));

        OsTraits.Current.ReplaceFile(replacement, old, TimeSpan.Zero);
        Assert.Contains("(D;;", Text(File(shared, "old")), StringComparison.Ordinal);
        Assert.False(File(shared, "old").AreAccessRulesProtected);
    }

    /// <summary>
    /// A file that was moved into a shared folder keeps the rights of its earlier folder. A save must not
    /// open it to the readers of the shared one.
    /// </summary>
    [Fact]
    public void On_Windows_a_moved_file_keeps_its_rights()
    {
        SkipElsewhere();
        var shared = Shared();
        var home = Directory.CreateDirectory(_folder.File("private"));
        var old = Path.Combine(shared.FullName, "old");
        System.IO.File.WriteAllText(Path.Combine(home.FullName, "old"), "old");
        System.IO.File.Move(Path.Combine(home.FullName, "old"), old);
        var copy = Path.Combine(shared.FullName, "new");
        System.IO.File.WriteAllText(copy, "new");
        var before = Rules(old);
        Assert.NotEqual(before, Rules(copy));

        OsTraits.Current.CopyAccess(old, copy);

        Assert.Equal(before, Rules(copy));

        static string[] Rules(string path) =>
            [
                .. new FileInfo(path)
                    .GetAccessControl()
                    .GetAccessRules(true, true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>()
                    .Select(rule =>
                        $"{rule.IdentityReference} {rule.FileSystemRights} {rule.AccessControlType}"
                    )
                    .Order(StringComparer.Ordinal),
            ];
    }

    [Fact]
    public void On_Windows_a_folder_that_is_open_to_others_is_closed()
    {
        SkipElsewhere();
        var shared = Shared();

        OsTraits.Current.MakeOwnerOnly(shared.FullName);

        var security = shared.GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);
        Assert.DoesNotContain(";BU)", Text(security), StringComparison.Ordinal);
    }

    [Fact]
    public void On_Windows_the_drive_of_the_system_stores_access_lists()
    {
        SkipElsewhere();

        Assert.True(OsTraits.Current.StoresAccess(_folder.File("missing", "folder")));
    }

    /// <summary>
    /// The answer is the same for a share that was asked in vain, so a pass alone does not show it. A trace of
    /// the names that the system looks up does.
    /// </summary>
    [Fact]
    public void On_Windows_a_share_is_not_asked()
    {
        SkipElsewhere();

        Assert.True(OsTraits.Current.StoresAccess(@"\\qkeyhold-test.invalid\share\settings"));
    }

    private static void SkipElsewhere() =>
        Assert.SkipUnless(Path.DirectorySeparatorChar == '\\', "Only Windows has access lists");

    /// <summary>A folder whose files every account can read, as outside the user's profile.</summary>
    private DirectoryInfo Shared()
    {
        var folder = Directory.CreateDirectory(_folder.File("shared"));
        var security = folder.GetAccessControl();
        security.AddAccessRule(
            new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
                FileSystemRights.Read,
                InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit,
                PropagationFlags.None,
                AccessControlType.Allow
            )
        );
        folder.SetAccessControl(security);
        return folder;
    }

    private static FileSecurity File(DirectoryInfo folder, string name) =>
        new FileInfo(Path.Combine(folder.FullName, name)).GetAccessControl();

    private static string Text(FileSystemSecurity security) =>
        security.GetSecurityDescriptorSddlForm(AccessControlSections.Access);

    private static void CheckOwn(FileSystemSecurity security)
    {
        using var identity = WindowsIdentity.GetCurrent();
        Assert.True(security.AreAccessRulesProtected, "It inherits.");
        Assert.Equal(
            new[] { "S-1-5-18", "S-1-5-32-544", identity.User!.Value }.Order(),
            security
                .GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .Select(rule =>
                {
                    Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
                    Assert.Equal(FileSystemRights.FullControl, rule.FileSystemRights);
                    return rule.IdentityReference.Value;
                })
                .Order()
        );
    }
}
