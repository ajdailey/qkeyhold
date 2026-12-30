using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Config;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>The files of recovery and who owns them, in one process and in two.</summary>
public sealed class RecoveryFolderTests : IDisposable
{
    private const string PathVariable = "QKEYHOLD_TEST_RECOVERY_FOLDER";
    private const string KillVariable = "QKEYHOLD_TEST_RECOVERY_KILL";

    private readonly TemporaryFolder _folder = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Root => _folder.File("data", "recovery");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task A_file_is_an_orphan_once_its_session_has_ended()
    {
        var recovery = At(Root);
        using (var slot = recovery.Claim())
        {
            Write(slot, "first");
            Write(slot, "second");
            var orphans = recovery.FindOrphans();
            Assert.Empty(orphans.Files);
            Assert.Single(orphans.Held);
        }

        using var orphan = Taken(recovery);

        // Whoever offers it owns it.
        Assert.Empty(At(Root).FindOrphans().Files);
        Assert.Equal("second", await TextAsync(orphan));
        Assert.InRange(orphan.Written, DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1));
        orphan.Remove();
        orphan.Dispose();
        Assert.Empty(Directory.GetFiles(Root));
    }

    [Fact]
    public void Folder_and_files_are_for_the_account_only()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix permissions.");
            return;
        }
        Directory.CreateDirectory(Root);
        File.SetUnixFileMode(Root, (UnixFileMode)0b111_101_101);
        using var slot = At(Root).Claim();
        Write(slot, "mock");

        Assert.Equal((UnixFileMode)0b111_000_000, File.GetUnixFileMode(Root));
        foreach (var path in Directory.GetFiles(Root))
        {
            Assert.Equal((UnixFileMode)0b110_000_000, File.GetUnixFileMode(path));
        }
    }

    /// <summary>The newest is what the user looks for first.</summary>
    [Fact]
    public void The_newest_orphan_is_first()
    {
        var recovery = At(Root);
        for (var i = 0; i < 3; i++)
        {
            using var slot = recovery.Claim();
            Write(slot, $"{i}");
        }
        var files = Directory.GetFiles(Root, "*.kdbx");
        for (var i = 0; i < files.Length; i++)
        {
            File.SetLastWriteTimeUtc(files[i], DateTime.UtcNow.AddHours(i == 1 ? 0 : -1 - i));
        }

        var orphans = recovery.FindOrphans().Files;

        Assert.Equal(3, orphans.Count);
        Assert.Equal(orphans.OrderByDescending(each => each.Written), orphans);
    }

    /// <summary>There can be thousands, so a list costs no handle and one look at the folder.</summary>
    [Fact]
    public void A_list_locks_nothing()
    {
        Directory.CreateDirectory(Root);
        var os = new RecordingTraits();
        for (var i = 0; i < 100; i++)
        {
            File.WriteAllText(Path.Combine(Root, $"{i:x32}.kdbx"), "mock");
        }

        Assert.Equal(100, At(Root, os).FindOrphans().Files.Count);

        // No lock file was opened, for that would have made it.
        Assert.Equal(100, Directory.GetFiles(Root).Length);
        Assert.Equal(-1, os.Buffer);
    }

    /// <summary>
    /// A session that starts has a lock and no file yet, so only an old lock without a file goes. The part
    /// of a killed write goes with its lock.
    /// </summary>
    [Fact]
    public void Only_what_is_surely_left_over_goes()
    {
        Directory.CreateDirectory(Root);
        var (young, old, empty) = (new string('1', 32), new string('2', 32), new string('3', 32));
        Make($"{young}.lock", 0);
        Make($"{young}.kdbx.0123456789abcdef.tmp", 0);
        Make($"{old}.lock", 2);
        Make($"{old}.kdbx.0123456789abcdef.tmp", 2);
        // A failed write of the drive; nobody knows what it held.
        Make($"{empty}.kdbx", 2, "");
        Make("notes.txt", 2);
        Make($"{new string('4', 32)}.kdbx.bak", 2);

        Assert.Empty(At(Root).FindOrphans().Files);

        Assert.DoesNotContain(Directory.GetFiles(Root), path =>
            Path.GetFileName(path).StartsWith(old, StringComparison.Ordinal)
        );
        Assert.Equal(5, Directory.GetFiles(Root).Length);

        void Make(string name, int days, string text = "mock")
        {
            File.WriteAllText(Path.Combine(Root, name), text);
            File.SetLastWriteTimeUtc(
                Path.Combine(Root, name),
                DateTime.UtcNow.AddDays(-days).AddMinutes(-1)
            );
        }
    }

    /// <summary>One leads out of the folder, one to a file in it. Neither hides the others.</summary>
    [Fact]
    public async Task A_link_is_no_recovery_file()
    {
        using (var slot = At(Root).Claim())
        {
            Write(slot, "whole");
        }
        File.WriteAllText(_folder.File("other"), "mock");
        File.WriteAllText(Path.Combine(Root, "inside"), "mock");
        // Before and after the real one in any order of the names.
        foreach (var digit in "0f")
        {
            Links.ToFile(
                Path.Combine(Root, $"{new string(digit, 32)}.kdbx"),
                _folder.File("other")
            );
            Links.ToFile(
                Path.Combine(Root, $"{new string(digit, 31)}5.kdbx"),
                Path.Combine(Root, "inside")
            );
        }

        using var orphan = Taken(At(Root));

        Assert.Equal("whole", await TextAsync(orphan));
        Assert.Equal("mock", File.ReadAllText(_folder.File("other")));
    }

    [Fact]
    public void Without_a_folder_there_are_no_orphans_and_none_is_made()
    {
        Assert.Empty(At(Root).FindOrphans().Files);
        Assert.False(Directory.Exists(Root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_file_of_another_process_is_its_own_until_it_ends(bool isKilled)
    {
        Directory.CreateDirectory(_folder.File("data"));
        var child = ChildTest.RunAsync(
            typeof(RecoveryFolderTests),
            nameof(Holds),
            (PathVariable, Root),
            (KillVariable, isKilled ? "1" : "0"),
            ("TMPDIR", _folder.Path),
            ("TEMP", _folder.Path),
            ("TMP", _folder.Path)
        );
        var isWritten = _folder.File("data", "written");
        await Wait.Until(() => File.Exists(isWritten) || child.IsCompleted);
        Assert.False(child.IsCompleted, child.IsCompleted ? (await child).Text : "");

        var file = Assert.Single(At(Root).FindOrphans().Files);
        Assert.Null(At(Root).Take(file, out var reason));
        Assert.Equal(SkipReason.InUse, reason);
        File.WriteAllText(_folder.File("data", "seen"), "");
        await child;

        // On Windows the system can hold the lock for a moment after the end.
        RecoverySlot? orphan = null;
        await Wait.Until(() => (orphan = At(Root).Take(file, out _)) is not null);
        using (orphan)
        {
            Assert.Equal("child", await TextAsync(orphan!));
        }
    }

    /// <summary>Runs only when named, by the test above.</summary>
    [Fact(Explicit = true)]
    public async Task Holds()
    {
        var root = Environment.GetEnvironmentVariable(PathVariable)!;
        using var slot = At(root).Claim();
        Write(slot, "child");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(root)!, "written"), "");
        await Wait.Until(() => File.Exists(Path.Combine(Path.GetDirectoryName(root)!, "seen")));
        if (Environment.GetEnvironmentVariable(KillVariable) == "1")
        {
            using var self = Process.GetCurrentProcess();
            self.Kill();
            self.WaitForExit();
        }
    }

    /// <summary>After a power failure the drive must know the new names and that the old ones are gone.</summary>
    [Fact]
    public void Each_change_of_a_name_is_flushed()
    {
        var os = new RecordingTraits();
        var folder = At(Root, os);

        using var slot = folder.Claim();
        // The folder itself can be new.
        Assert.Equal([Path.GetDirectoryName(Root)!], os.Take());
        Write(slot, "mock");
        Assert.Equal([Root], os.Take());
        Assert.True(slot.Remove());
        Assert.Equal([Root], os.Take());
    }

    /// <summary>The content comes first, or a power failure leaves a name without one.</summary>
    [Fact]
    public void The_content_is_flushed_before_the_file_gets_its_name()
    {
        var os = new RecordingTraits();
        using var slot = At(Root, os).Claim();
        os.Steps.Clear();

        Write(slot, "mock");

        Assert.Equal(["flush", "move"], os.Steps);
        // With one, a write that failed would be repeated by the dispose.
        Assert.Equal(0, os.Buffer);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_lock_goes_with_its_file_and_not_before(bool hasFile)
    {
        var slot = At(Root).Claim();
        Write(slot, "mock");
        if (!hasFile)
        {
            Assert.True(slot.Remove());
        }

        slot.Dispose();
        // Nothing happens twice: another session can have the place by now.
        slot.Dispose();

        Assert.Equal(hasFile ? 2 : 0, Directory.GetFiles(Root).Length);
    }

    /// <summary>Somebody deleted the lock file, and another process has made its own there.</summary>
    [Fact]
    public void The_lock_of_another_stays()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Nobody can delete it there.");
        var slot = At(Root).Claim();
        var held = Assert.Single(Directory.GetFiles(Root));
        // Made before the old one goes, or it can get the same number.
        File.WriteAllText(_folder.File("theirs"), "theirs");
        File.Move(_folder.File("theirs"), held, overwrite: true);

        slot.Dispose();

        Assert.Equal("theirs", File.ReadAllText(held));
    }

    /// <summary>A program can hold it. The next look deletes it, once it is old.</summary>
    [Fact]
    public void A_lock_file_that_stays_is_no_failure()
    {
        var os = new RecordingTraits { KeepsFiles = true };
        var slot = At(Root, os).Claim();

        slot.Dispose();

        Assert.Single(Directory.GetFiles(Root));
        Assert.Empty(At(Root).FindOrphans().Files);
        Assert.Single(Directory.GetFiles(Root));
        var later = At(Root);
        later.Clock = new LaterClock();
        Assert.Empty(later.FindOrphans().Files);
        Assert.Empty(Directory.GetFiles(Root));
    }

    /// <summary>Only the version that was read is known to be needless.</summary>
    [Fact]
    public async Task A_file_that_changed_since_it_was_read_stays()
    {
        using (var made = At(Root).Claim())
        {
            Write(made, "first");
        }
        using var slot = Taken(At(Root));
        Assert.False(slot.Remove());
        Assert.Equal("first", await TextAsync(slot));
        Assert.True(slot.IsInPlace);
        File.WriteAllText(Directory.GetFiles(Root, "*.kdbx")[0], "second");

        Assert.False(slot.IsInPlace);
        Assert.False(slot.Remove());

        Assert.Equal("second", await TextAsync(slot));
        Assert.True(slot.Remove());
        Assert.False(slot.HasFile);
    }

    /// <summary>The session that ends deletes its lock file right after somebody else has opened it.</summary>
    [Fact]
    public void A_lock_file_that_is_gone_gives_no_ownership()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Nobody can delete an open file there.");
        using (var made = At(Root).Claim())
        {
            Write(made, "mock");
        }
        var orphan = Assert.Single(At(Root).FindOrphans().Files);

        Assert.Null(At(Root, new LateTraits()).Take(orphan, out var reason));

        Assert.Equal(SkipReason.InUse, reason);
        using var slot = Taken(At(Root));
    }

    /// <summary>Within a process nothing depends on the locks of the drive.</summary>
    [Fact]
    public void A_place_of_this_process_is_none_for_its_other_sessions()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Nobody can delete the lock file there.");
        var folder = At(Root);
        using (var made = folder.Claim())
        {
            Write(made, "mock");
        }
        var earlier = Assert.Single(folder.FindOrphans().Files);
        using var slot = Taken(folder);
        // As on a drive without locks.
        File.Delete(Directory.GetFiles(Root, "*.lock")[0]);

        Assert.Empty(folder.FindOrphans().Files);
        Assert.Empty(At(Root).FindOrphans().Files);
        Assert.Null(At(Root).Take(earlier, out var reason));
        Assert.Equal(SkipReason.InUse, reason);
    }

    [Fact]
    public void The_defaults_follow_the_settings_folder()
    {
        var settings = RecoverySettings.Default(
            new SettingsLocation(_folder.Path, SettingsMode.Portable)
        );

        Assert.Equal(_folder.File("recovery"), settings.Folder);
        Assert.True(settings.LockLimit < TimeSpan.FromSeconds(5));
    }

    private static RecoveryFolder At(string root, OsTraits? os = null) =>
        new(
            new RecoverySettings(root, TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(4)),
            os ?? OsTraits.Current,
            NullLogger.Instance
        );

    /// <summary>Takes the only file.</summary>
    private static RecoverySlot Taken(RecoveryFolder folder) =>
        folder.Take(Assert.Single(folder.FindOrphans().Files), out _)
        ?? throw new InvalidOperationException("Not taken.");

    private static void Write(RecoverySlot slot, string text) =>
        Assert.Same(
            slot,
            slot.Write(stream => stream.Write(System.Text.Encoding.UTF8.GetBytes(text)), Cancel)
        );

    private static async Task<string> TextAsync(RecoverySlot slot)
    {
        using var content = await slot.ReadAsync(Cancel);
        using var reader = new StreamReader(content.OpenRead());
        return await reader.ReadToEndAsync(Cancel);
    }

    /// <summary>Notes what is flushed and in which order.</summary>
    private sealed class RecordingTraits : PassThroughTraits
    {
        private readonly List<string> _flushed = [];

        internal List<string> Steps { get; } = [];
        internal int Buffer { get; private set; } = -1;
        internal bool KeepsFiles { get; init; }

        /// <summary>The folders that were flushed since the last call.</summary>
        internal string[] Take()
        {
            string[] result = [.. _flushed];
            _flushed.Clear();
            return result;
        }

        public override void FlushFolder(string folder)
        {
            _flushed.Add(folder);
            base.FlushFolder(folder);
        }

        public override void MoveFile(string source, string target, TimeSpan patience)
        {
            Steps.Add("move");
            base.MoveFile(source, target, patience);
        }

        public override void DeleteFile(string path, TimeSpan patience)
        {
            if (KeepsFiles)
            {
                throw Held();
            }
            base.DeleteFile(path, patience);
        }

        public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
        {
            Buffer = options.BufferSize;
            return new Recorder(path, options, Steps);
        }
    }

    private sealed class Recorder(string path, FileStreamOptions options, List<string> steps)
        : FileStream(path, options)
    {
        public override void Flush(bool flushToDisk)
        {
            if (flushToDisk)
            {
                steps.Add("flush");
            }
            base.Flush(flushToDisk);
        }
    }

    /// <summary>Whatever it opens is deleted by its owner in the same moment.</summary>
    private sealed class LateTraits : PassThroughTraits
    {
        public override FileStream OpenOwnerOnly(string path, FileStreamOptions options)
        {
            var file = base.OpenOwnerOnly(path, options);
            File.Delete(path);
            return file;
        }
    }
}
