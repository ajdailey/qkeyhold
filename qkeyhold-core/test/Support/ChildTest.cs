using System.Diagnostics;

namespace QKeyhold.Testing;

/// <summary>Runs a test of this assembly, or a program, in a process of its own.</summary>
internal static class ChildTest
{
    private const string _bash = "/bin/bash";

    /// <summary>Runs one explicit test to its end.</summary>
    /// <param name="type">The test class.</param>
    /// <param name="method">A test with <c>Explicit = true</c>.</param>
    /// <param name="variables">What the environment of the process gets.</param>
    /// <returns>The exit code and everything the process wrote.</returns>
    internal static async Task<(int Code, string Text)> RunAsync(
        Type type,
        string method,
        params (string Name, string Value)[] variables
    ) => await RunAsync(type, method, null, variables);

    /// <summary>Runs one explicit test to its end with a limit on the size of its files.</summary>
    /// <param name="type">The test class.</param>
    /// <param name="method">A test with <c>Explicit = true</c>.</param>
    /// <param name="kilobytes">The limit, or null; only Linux and macOS have one.</param>
    /// <param name="variables">What the environment of the process gets.</param>
    /// <returns>The exit code and everything the process wrote.</returns>
    internal static async Task<(int Code, string Text)> RunAsync(
        Type type,
        string method,
        int? kilobytes,
        (string Name, string Value)[] variables
    )
    {
        var start = Program(type, method);
        if (kilobytes is { } limit)
        {
            // Bash counts in units of 1,024 bytes; other shells differ. The text holds one number, and what it
            // starts comes as arguments.
            string[] shell = ["-c", $"ulimit -f {limit}; exec \"$0\" \"$@\"", start.FileName];
            start = new ProcessStartInfo(_bash, [.. shell, .. start.ArgumentList]);
            // The runtime makes a file of 2 GiB in memory for it.
            start.Environment["DOTNET_EnableWriteXorExecute"] = "0";
        }
        var (code, output, errors) = await RunAsync(start, variables);
        return (code, output + errors);
    }

    /// <summary>
    /// Puts the temporary files of a child into a folder of the test, which deletes them with its own. A child
    /// that is ended leaves them.
    /// </summary>
    /// <param name="folder">An existing folder.</param>
    internal static (string Name, string Value)[] Temporary(string folder) =>
        [("TMPDIR", folder), ("TMP", folder), ("TEMP", folder)];

    /// <summary>What runs one explicit test of this assembly.</summary>
    /// <param name="type">The test class.</param>
    /// <param name="method">A test with <c>Explicit = true</c>.</param>
    internal static ProcessStartInfo Program(Type type, string method)
    {
        var runner = Environment.ProcessPath!;
        string[] program =
            Path.GetFileNameWithoutExtension(runner) == "dotnet" ? [type.Assembly.Location] : [];
        return new ProcessStartInfo(
            runner,
            [.. program, "-method", $"{type.FullName}.{method}", "-explicit", "only", "-noColor"]
        );
    }

    /// <summary>Runs a program of the system, which has to succeed.</summary>
    /// <returns>Its output, without its errors.</returns>
    internal static async Task<string> OutputAsync(
        string program,
        string[] arguments,
        params (string Name, string Value)[] variables
    )
    {
        var since = Stopwatch.GetTimestamp();
        var (code, output, errors) = await TryAsync(program, arguments, variables);
        Assert.True(
            code == 0,
            $"{program} ended with {code} after {Stopwatch.GetElapsedTime(since)}: {output}{errors}"
        );
        return output;
    }

    /// <summary>Runs a program of the system, which can fail.</summary>
    internal static Task<(int Code, string Output, string Errors)> TryAsync(
        string program,
        string[] arguments,
        params (string Name, string Value)[] variables
    ) => RunAsync(new ProcessStartInfo(program, arguments), variables);

    private static Task<(int Code, string Output, string Errors)> RunAsync(
        ProcessStartInfo start,
        (string Name, string Value)[] variables
    )
    {
        foreach (var (name, value) in variables)
        {
            start.Environment[name] = value;
        }
        return ChildProcess.RunAsync(start);
    }
}
