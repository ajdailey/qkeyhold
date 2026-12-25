using QKeyhold.Kdbx;

namespace QKeyhold.Tool;

/// <summary>The entry point of the developer tool, which is in no bundle.</summary>
internal static class Program
{
    private static int Main(string[] arguments) =>
        new Tool(new KdbxReader(), new ConsolePassword(), Console.Out, Console.Error).Run(
            arguments,
            Environment.CurrentDirectory
        );
}
