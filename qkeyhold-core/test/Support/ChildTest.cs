using System.Diagnostics;

namespace QKeyhold.Testing;

/// <summary>Runs a test of this assembly, or a program, in a process of its own.</summary>
internal static class ChildTest
{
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
        var runner = Environment.ProcessPath!;
        string[] program =
            Path.GetFileNameWithoutExtension(runner) == "dotnet" ? [type.Assembly.Location] : [];
        string[] arguments =
        [
            .. program,
            "-method",
            $"{type.FullName}.{method}",
            "-explicit",
            "only",
            "-noColor",
        ];
        if (kilobytes is { } limit)
        {
            // Bash counts in units of 1,024 bytes; other shells differ.
            arguments = ["-c", $"ulimit -f {limit}; exec \"$0\" \"$@\"", runner, .. arguments];
            runner = "/bin/bash";
        }
        var start = new ProcessStartInfo(runner, arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // Its pipe and socket in the folder for temporary files stay when a test ends its process.
        start.Environment["DOTNET_EnableDiagnostics"] = "0";
        if (kilobytes is not null)
        {
            // The runtime makes a file of 2 GiB in memory for it.
            start.Environment["DOTNET_EnableWriteXorExecute"] = "0";
        }
        foreach (var (name, value) in variables)
        {
            start.Environment[name] = value;
        }
        return await RunAsync(start);
    }

    /// <summary>Runs a program of the system, which has to succeed.</summary>
    /// <returns>What it wrote.</returns>
    internal static async Task<string> OutputAsync(string program, string[] arguments)
    {
        var (code, text) = await TryAsync(program, arguments);
        Assert.True(code == 0, $"{program}: {code} {text}");
        return text;
    }

    /// <summary>Runs a program of the system, which can fail.</summary>
    internal static async Task<(int Code, string Text)> TryAsync(
        string program,
        string[] arguments
    ) =>
        await RunAsync(
            new ProcessStartInfo(program, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            }
        );

    private static async Task<(int Code, string Text)> RunAsync(ProcessStartInfo start)
    {
        using var process = Process.Start(start)!;
        var texts = Task.WhenAll(
            process.StandardOutput.ReadToEndAsync(CancellationToken.None),
            process.StandardError.ReadToEndAsync(CancellationToken.None)
        );
        try
        {
            await texts.Bounded(TestSettings.ProcessBound);
            await process.WaitForExitAsync(CancellationToken.None).Bounded();
            return (process.ExitCode, string.Concat(await texts));
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            var text = string.Concat(await texts.Bounded());
            Assert.Fail($"Not at its end after {TestSettings.ProcessBound}: {text}");
            throw;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None).Bounded();
            }
        }
    }
}
