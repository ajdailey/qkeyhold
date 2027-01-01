using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Logging;

/// <summary>
/// Writes the error that ends the program to a crash file, and ends the program. .NET would print the error to
/// standard error, and on Windows into the event log, with its message, which can quote a private text. So the
/// program ends before that, with the text of <see cref="FailureText"/>.
/// </summary>
/// <param name="heading">The first line of a crash file, such as the program's version.</param>
/// <param name="os">Creates the file for the user's account only.</param>
public sealed class UnhandledErrors(string heading, OsTraits os)
{
    /// <summary>The log folder; null, the default, writes no file.</summary>
    public string? Folder { get; set; }

    /// <summary>Ends the program with a text on standard error. A test gives its own.</summary>
    internal Action<string> End { private get; init; } = Environment.FailFast;

    /// <summary>Handles each error that nobody catches, until the process ends.</summary>
    public void Register() =>
        AppDomain.CurrentDomain.UnhandledException += (_, crash) => Handle(crash.ExceptionObject);

    /// <summary>Writes the file and ends the program.</summary>
    /// <param name="error">The error.</param>
    internal void Handle(object error)
    {
        var text = Describe(error);
        if (Folder is { } folder)
        {
            CrashLog.Write(folder, os, heading, text);
        }
        End(text);
    }

    private static string Describe(object error)
    {
        try
        {
            return error is Exception exception
                ? FailureText.Of(exception)
                : $"{error.GetType().FullName}";
        }
        catch (Exception)
        {
            // For example without memory. The program must not end with the text of .NET then.
            return "An error that cannot be described";
        }
    }
}
