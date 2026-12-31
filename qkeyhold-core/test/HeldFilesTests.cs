using QKeyhold.Core.Util.Os;
using Xunit.Sdk;

namespace QKeyhold.Core.Tests;

/// <summary>What a test waits for after it has ended a process.</summary>
public sealed class HeldFilesTests : IDisposable
{
    private const string FolderVariable = "QKEYHOLD_TEST_HELD_FOLDER";

    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    /// <summary>One that this process keeps is a defect of the test, and is named.</summary>
    [Fact]
    public async Task A_file_that_is_open_is_named()
    {
        Directory.CreateDirectory(_folder.File("below"));
        File.WriteAllText(_folder.File("free"), "");
        var path = _folder.File("below", "held");
        File.WriteAllText(path, "");
        await using (OsTraits.Current.OpenExisting(path, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(path, HeldFiles.FirstIn(_folder.Path));
        }

        await HeldFiles.ReleasedAsync(_folder.Path);
    }

    /// <summary>Only the lock tells that; what this process has open does not have the file.</summary>
    [Fact]
    public async Task A_file_of_a_child_is_held_until_the_child_is_ended()
    {
        var folder = Directory.CreateDirectory(_folder.File("below")).FullName;
        var start = ChildTest.Program(typeof(HeldFilesTests), nameof(Holds));
        start.Environment[FolderVariable] = _folder.Path;
        foreach (var (name, value) in ChildTest.Temporary(_folder.Path))
        {
            start.Environment[name] = value;
        }
        await using (var child = ChildProcess.Start(start))
        {
            await child.Until(Wait.Until(() => File.Exists(_folder.File("started"))));

            Assert.Equal(Path.Combine(folder, "held"), HeldFiles.FirstIn(folder));
        }

        await HeldFiles.ReleasedAsync(folder);
    }

    /// <summary>Runs only when named, by the test above, which ends it.</summary>
    [Fact(Explicit = true)]
    public void Holds()
    {
        var folder = Environment.GetEnvironmentVariable(FolderVariable)!;
        using var held = new FileStream(
            Path.Combine(folder, "below", "held"),
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None
        );
        File.WriteAllText(Path.Combine(folder, "started"), "");
        using var never = new ManualResetEvent(false);
        never.WaitOne();
    }

    /// <summary>A stream that is disposed late is a defect too, so there is no wait where none is needed.</summary>
    [Fact]
    public async Task A_file_that_is_closed_late_fails()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "The system itself can hold a file there.");
        var path = _folder.File("late");
        await using var held = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None
        );

        var released = HeldFiles.ReleasedAsync(_folder.Path);

        Assert.True(released.IsCompleted);
        Assert.Contains(
            path,
            (await Assert.ThrowsAsync<FailException>(() => released)).Message,
            StringComparison.Ordinal
        );
    }

    /// <summary>An open file without a lock, a deleted one included.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_without_a_lock_is_named_on_Linux(bool isDeleted)
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux(),
            "Only there the system lists what a process has open."
        );
        var path = _folder.File("held");
        File.WriteAllText(path, "");
        using (new LinuxFile().Keep(path))
        {
            if (isDeleted)
            {
                File.Delete(path);
            }

            Assert.StartsWith(path, HeldFiles.FirstIn(_folder.Path), StringComparison.Ordinal);
        }

        Assert.Null(HeldFiles.FirstIn(_folder.Path));
    }
}
