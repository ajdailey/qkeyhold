using System.IO.Pipes;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>A process that does its work and then waits while its memory is searched.</summary>
internal static class SearchedChild
{
    private const string FolderName = "QKEYHOLD_TEST_SEARCHED";

    /// <summary>In the other process: the folder of the test.</summary>
    internal static string Folder => Environment.GetEnvironmentVariable(FolderName)!;

    /// <summary>In the other process: works, collects what is let go of, and waits for the search.</summary>
    internal static async Task RunAsync(Action work)
    {
        var marker = File.ReadAllBytes(Path.Combine(Folder, "marker"));
        // On a thread of the pool, as in the program.
        await Task.Run(work, CancellationToken.None);
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        using var parent = new NamedPipeClientStream(Path.Combine(Folder, "signal"));
        await parent.ConnectAsync(CancellationToken.None);
        await parent.WriteAsync(
            BitConverter.GetBytes(Environment.ProcessId),
            CancellationToken.None
        );
        // Until the parent closes its end, or ends itself.
        await parent.ReadAtLeastAsync(
            new byte[1],
            1,
            throwOnEndOfStream: false,
            CancellationToken.None
        );
        GC.KeepAlive(marker);
    }

    /// <summary>Runs an explicit test, which calls <see cref="RunAsync"/>, and searches its process.</summary>
    /// <param name="type">The test class.</param>
    /// <param name="method">The test.</param>
    /// <param name="folder">What the other process needs is in it.</param>
    /// <param name="needles">Makes what to look for, once the other process is done.</param>
    /// <returns>How often each was found. The search has found a marker too.</returns>
    internal static async Task<Dictionary<string, int>> SearchAsync(
        Type type,
        string method,
        TemporaryFolder folder,
        Func<Dictionary<string, byte[]>> needles
    )
    {
        var marker = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(folder.File("marker"), marker);
        await using var pipe = new NamedPipeServerStream(
            folder.File("signal"),
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous
        );
        var run = ChildTest.RunAsync(
            type,
            method,
            (FolderName, folder.Path),
            ("DOTNET_GCHeapHardLimit", "0x20000000")
        );
        var ready = pipe.WaitForConnectionAsync(TestContext.Current.CancellationToken);
        if (await Task.WhenAny(ready, run).Bounded(TestSettings.ProcessBound) != ready)
        {
            Assert.Fail((await run).Text);
        }
        var number = new byte[sizeof(int)];
        await pipe.ReadExactlyAsync(number, TestContext.Current.CancellationToken)
            .AsTask()
            .Bounded(TestSettings.ProcessBound);
        var found = MemorySearch.Count(
            BitConverter.ToInt32(number),
            new Dictionary<string, byte[]>(needles()) { ["marker"] = marker }
        );
        await pipe.DisposeAsync();
        var (code, text) = await run;
        Assert.True(code == 0, text);
        Assert.True(found.Remove("marker"));
        return found;
    }
}
