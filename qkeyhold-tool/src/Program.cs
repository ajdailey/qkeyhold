using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;
using QKeyhold.Crypto;
using QKeyhold.Kdbx;

namespace QKeyhold.Tool;

/// <summary>The entry point of the developer tool, which is in no bundle.</summary>
internal static class Program
{
    private static int Main(string[] arguments)
    {
        new UnhandledErrors("qkeyhold-tool", OsTraits.Current).Register();
        var argon2 = new Argon2();
        var ciphers = new StreamCiphers();
        var tool = new Tool(
            new KdbxReader(argon2, ciphers),
            new KdbxWriter(argon2, ciphers),
            new ConsolePassword(),
            Console.Out,
            Console.Error
        );
        OsTraits.Current.SurviveSizeLimit();
        if (OsTraits.Current.KeepOutOfDumps() is { } reason)
        {
            Console.Error.WriteLine($"A crash can write the password to the drive: {reason}");
        }
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += Stop;
        try
        {
            return tool.Run(arguments, Environment.CurrentDirectory, cancel.Token);
        }
        finally
        {
            Console.CancelKeyPress -= Stop;
        }

        // At any other time Ctrl+C ends the program at once, also at the question for the password.
        void Stop(object? sender, ConsoleCancelEventArgs e)
        {
            if (tool.IsWriting)
            {
                e.Cancel = true;
                cancel.Cancel();
            }
        }
    }
}
