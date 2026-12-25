using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>
/// The lock of a file ends when we close it, also while a program we start has a copy of its number.
/// </summary>
public sealed class LockedFileTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public LockedFileTests() => File.WriteAllText(FilePath, "mock");

    private string FilePath => _folder.File("a");

    public void Dispose() => _folder.Dispose();

    /// <summary>How a file is closed.</summary>
    public enum Closing
    {
        Dispose,
        DisposeAsync,
        Finalizer,
        OwnerOnly,
    }

    /// <summary>The copy stands for that of a process between its start and its program.</summary>
    [Theory]
    [InlineData(Closing.Dispose)]
    [InlineData(Closing.DisposeAsync)]
    [InlineData(Closing.Finalizer)]
    [InlineData(Closing.OwnerOnly)]
    public async Task No_copy_of_the_number_keeps_the_lock(Closing by)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such copy.");
        var copy = await OpenAndEndAsync(by);
        try
        {
            if (by == Closing.Finalizer)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.Null(Record.Exception(Open));
        }
        finally
        {
            Assert.Equal(0, Close(copy));
        }
    }

    /// <summary>Opens the file for one alone while other threads start programs.</summary>
    [Fact]
    public async Task Programs_that_are_started_keep_no_lock()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such copy.");
        using var end = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken
        );
        var starts = Enumerable
            .Range(0, 3)
            .Select(_ =>
                Task.Run(
                    async () =>
                    {
                        for (var i = 0; i < 200 && !end.IsCancellationRequested; i++)
                        {
                            using var process = Process.Start("true");
                            await process.WaitForExitAsync(CancellationToken.None).Bounded();
                        }
                    },
                    CancellationToken.None
                )
            )
            .ToArray();
        var all = Task.WhenAll(starts);

        // Fewer rounds on a slow computer, or the watchdog takes them for a hang.
        var start = Stopwatch.GetTimestamp();
        var failure = Record.Exception(() =>
        {
            while (!all.IsCompleted && Stopwatch.GetElapsedTime(start).TotalSeconds < 30)
            {
                Open();
            }
        });

        await end.CancelAsync();
        await all.Bounded();
        Assert.Null(failure);
    }

    /// <summary>
    /// What is not passed on goes through a shared buffer, which keeps a part of a key file, or uses another
    /// position in the file.
    /// </summary>
    [Fact]
    public void Every_member_that_reads_or_writes_is_passed_on()
    {
        string[] same =
        [
            "DisposeAsync",
            "Finalize",
            "get_CanRead",
            "get_CanSeek",
            "get_CanWrite",
            "get_Handle",
            "get_IsAsync",
            "get_Name",
            "Lock",
            "Unlock",
        ];
        const BindingFlags all =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        Assert.Equal(
            same,
            typeof(LockedFile)
                .GetMethods(all)
                .Where(method => method.IsVirtual && method.DeclaringType == typeof(FileStream))
                .Select(method => method.Name)
                .Order(StringComparer.OrdinalIgnoreCase)
        );
    }

    private void Open() =>
        OsTraits.Current.OpenExisting(FilePath, FileAccess.ReadWrite, FileShare.None).Dispose();

    /// <summary>In a method of its own, so that nothing refers to the file afterwards.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private async Task<int> OpenAndEndAsync(Closing by)
    {
        var file =
            by == Closing.OwnerOnly
                ? OsTraits.Current.OpenOwnerOnly(
                    FilePath,
                    new FileStreamOptions
                    {
                        Mode = FileMode.OpenOrCreate,
                        Access = FileAccess.ReadWrite,
                        Share = FileShare.None,
                    }
                )
                : OsTraits.Current.OpenExisting(FilePath, FileAccess.ReadWrite, FileShare.None);
        Assert.NotNull(Record.Exception(Open));
        var copy = Copy((int)file.SafeFileHandle.DangerousGetHandle());
        Assert.True(copy >= 0);
        switch (by)
        {
            case Closing.Finalizer:
                break;
            case Closing.DisposeAsync:
                await file.DisposeAsync();
                break;
            default:
                file.Dispose();
                break;
        }
        return copy;
    }

    [DllImport("libc", EntryPoint = "dup")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Copy(int number);

    [DllImport("libc", EntryPoint = "close")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Close(int number);
}
