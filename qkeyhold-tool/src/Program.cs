using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx;

namespace QKeyhold.Tool;

/// <summary>The entry point of the developer tool, which is in no bundle.</summary>
internal static class Program
{
    private static int Main(string[] arguments)
    {
        var tool = new Tool(
            new KdbxReader(),
            new KdbxWriter(),
            new ConsolePassword(),
            Console.Out,
            Console.Error
        );
        OsTraits.Current.SurviveSizeLimit();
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
