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
