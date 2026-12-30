using System.Diagnostics;
using System.IO.Pipes;
using QKeyhold.Core.IO;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>
/// A pipe, a socket or a device at a path. An open would wait for a writer forever, where no time limit
/// and no cancel reaches it.
/// </summary>
public sealed class SpecialFileTests : StoreTest
{
    private string SpecialPath => Path.Combine(Home, "special.kdbx");

    public static TheoryData<SpecialKind> Kinds => [.. Enum.GetValues<SpecialKind>()];

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_read_fails_at_once(SpecialKind kind)
    {
        await SpecialFile.MakeAsync(kind, SpecialPath);
        var start = Stopwatch.GetTimestamp();

        await RunAsync(kind, () =>
            Assert.ThrowsAsync<NotAFileException>(() =>
                new SteadyFile(SpecialPath, 1 << 20, OsTraits.Current).ReadAsync(Cancel)
            )
        );

        // Not tried again, which would take a second at least.
        Assert.InRange(Stopwatch.GetElapsedTime(start), TimeSpan.Zero, TestSettings.Bound);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_store_names_it(SpecialKind kind)
    {
        await SpecialFile.MakeAsync(kind, SpecialPath);
        var store = Store();

        var result = await RunAsync(kind, () =>
            store.OpenAsync(Reference(store, SpecialPath), Cancel)
        );

        Assert.Equal(new LoadResult.Failed(LoadError.NotAFile), result);
    }

    /// <summary>Asked of the open file, whatever has opened it. .NET takes a device for a file with a position.</summary>
    [Fact]
    public async Task A_device_that_the_caller_opens_is_refused()
    {
        await SpecialFile.MakeAsync(SpecialKind.Device, SpecialPath);
        using var open = File.OpenRead(SpecialPath);
        Assert.True(open.CanSeek);

        Assert.False(Refused(open).IsNullDevice);
        await Assert.ThrowsAsync<NotAFileException>(() =>
            new SteadyFile(SpecialPath, 1 << 20, OsTraits.Current).UseAsync(
                () => File.OpenRead(SpecialPath),
                (_, _) => Task.FromResult(0),
                Cancel
            )
        );
    }

    [Fact]
    public void The_null_device_is_named()
    {
        var path = OperatingSystem.IsWindows() ? @"\\.\NUL" : "/dev/null";
        Assert.True(Refused(path).IsNullDevice);
        using var open = new FileStream(
            path,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.ReadWrite
        );
        Assert.True(Refused(open).IsNullDevice);
    }

    [Fact]
    public void A_link_to_the_null_device_is_told_by_what_is_open()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has none in a folder.");
        Links.ToFile(SpecialPath, "/dev/null");
        // The name alone means nothing.
        var file = Path.Combine(Home, "null");
        File.WriteAllText(file, "mock");

        Assert.True(Refused(SpecialPath).IsNullDevice);
        using var open = OsTraits.Current.OpenExisting(
            file,
            FileAccess.Read,
            OsTraits.Current.Reader
        );
        OsTraits.Current.RequireRegularFile(open);
    }

    /// <summary>It took the place of the database.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_save_does_not_replace_it(SpecialKind kind)
    {
        var store = Store();
        var stamp = await StampAsync(store);

        foreach (var isLate in (bool[])[false, true])
        {
            File.Delete(FilePath);
            if (isLate)
            {
                File.WriteAllText(FilePath, Old);
                store.Step = step =>
                {
                    if (step == SaveStep.RightsCopied)
                    {
                        File.Delete(FilePath);
                        SpecialFile.MakeAsync(kind, FilePath).GetAwaiter().GetResult();
                    }
                };
            }
            else
            {
                await SpecialFile.MakeAsync(kind, FilePath);
            }

            var result = await RunAsync(
                kind,
                () => store.SaveAsync(Reference(store), new MockContent(New), stamp, Cancel),
                FilePath
            );

            Assert.Equal(new SaveResult.Changed(false), result);
            Assert.Equal(["mock.kdbx"], Left());
        }
    }

    /// <summary>One with the name of a temporary file does not hold up a save.</summary>
    [Fact]
    public async Task A_pipe_among_the_temporary_files_is_left_alone()
    {
        const string name = "~qkeyhold-0123456789abcdef0123456789abcdef.tmp";
        var path = Path.Combine(Home, name);
        await SpecialFile.MakeAsync(SpecialKind.Pipe, path);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));

        var result = await RunAsync(SpecialKind.Pipe, () => SaveAsync(Store()), path);

        Is<SaveResult.Saved>(result);
        Assert.Equal(["mock.kdbx", name], Left());
    }

    /// <summary>By their full names, which <c>ConfiguredPath</c> refuses before.</summary>
    [Fact]
    public async Task On_Windows_a_pipe_and_a_device_are_refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these names.");
        var name = $"qkeyhold-mock-{Guid.NewGuid():N}";
        await using var pipe = new NamedPipeServerStream(name);

        foreach (var path in (string[])[$@"\\.\pipe\{name}", @"\\.\NUL"])
        {
            await RunAsync(SpecialKind.Device, () =>
                Assert.ThrowsAsync<NotAFileException>(() =>
                    new SteadyFile(path, 1 << 20, OsTraits.Current).ReadAsync(Cancel)
                )
            );
        }
    }

    private static NotAFileException Refused(string path) =>
        Assert.Throws<NotAFileException>(() =>
            OsTraits.Current.OpenExisting(path, FileAccess.Read, OsTraits.Current.Reader).Dispose()
        );

    private static NotAFileException Refused(FileStream open) =>
        Assert.Throws<NotAFileException>(() => OsTraits.Current.RequireRegularFile(open));

    /// <summary>Runs on another thread, which a blocked open would not give back.</summary>
    private async Task<T> RunAsync<T>(SpecialKind kind, Func<Task<T>> work, string? path = null)
    {
        try
        {
            return await Task.Run(work, Cancel).Bounded();
        }
        finally
        {
            SpecialFile.Release(kind, path ?? SpecialPath);
        }
    }
}
