using System.Runtime.CompilerServices;
using System.Text;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Logging;

/// <summary>A process of this assembly that ends on an error, when the variables below ask for it.</summary>
public sealed class CrashProgram
{
    /// <summary>The log folder. Set, the process has the handler of the program.</summary>
    internal const string Folder = "QKEYHOLD_TEST_CRASH_FOLDER";

    /// <summary>The exit code on Linux and macOS, where the end is an exit.</summary>
    internal const int Code = 6;

    /// <summary>The bytes a pipe of <c>Process</c> holds on Windows.</summary>
    internal const int PipeSize = 4096;

    /// <summary>The characters of <see cref="Ends_with_a_long_text"/>, more than a pipe holds.</summary>
    private const int _long = 1_000_000;

    /// <summary>
    /// Registers the handler before the one of the test runner, which would print the message and exit. On Linux and
    /// macOS the end is an exit: with the real one, some systems write a report outside the folder of the test.
    /// </summary>
    [ModuleInitializer]
    internal static void Register()
    {
        if (Environment.GetEnvironmentVariable(Folder) is not { } folder)
        {
            return;
        }
        new UnhandledErrors("QKeyhold 1", OsTraits.Current)
        {
            Folder = folder,
            End = OperatingSystem.IsWindows()
                ? null
                : error =>
                {
                    Console.Error.Write(error);
                    Environment.Exit(Code);
                },
        }.Register();
    }

    /// <summary>Runs only when named. On a thread of its own, as the runner catches what a test throws.</summary>
    [Fact(Explicit = true)]
    public void Crashes()
    {
        Assert.NotNull(Environment.GetEnvironmentVariable(Folder));
        var thread = new Thread(() =>
            throw new InvalidOperationException("flagword", new IOException("No /x/flagword_key"))
        );
        thread.Start();
        thread.Join();
    }

    /// <summary>Runs only when named, on Windows.</summary>
    [Fact(Explicit = true)]
    public void Ends_with_a_long_text()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "The end of the other systems writes a report."
        );
        OsTraits.Current.EndAfterError(new string('m', _long));
    }

    /// <summary>Runs only when named, on Windows.</summary>
    [Fact(Explicit = true)]
    public void Ends_with_a_full_pipe() => EndFull("mock");

    /// <summary>Runs only when named, on Windows.</summary>
    [Fact(Explicit = true)]
    public void Ends_with_a_full_pipe_and_a_long_text() => EndFull(new string('m', _long));

    private static void EndFull(string text)
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "The end of the other systems writes a report."
        );
        using (var errors = Console.OpenStandardError())
        {
            errors.Write(Encoding.ASCII.GetBytes(new string('f', PipeSize)));
        }
        OsTraits.Current.EndAfterError(text);
    }
}
