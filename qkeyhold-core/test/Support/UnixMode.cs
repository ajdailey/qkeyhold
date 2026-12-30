namespace QKeyhold.Testing;

/// <summary>The mode of a file, for tests that are skipped on Windows.</summary>
internal static class UnixMode
{
#pragma warning disable CA1416 // The callers are skipped on Windows.
    internal static UnixFileMode Of(string path) => File.GetUnixFileMode(path);

    internal static void Set(string path, UnixFileMode mode) => File.SetUnixFileMode(path, mode);

    /// <summary>
    /// Skips the test on Windows and on a drive that shows the same mode for every file, such as exFAT.
    /// </summary>
    /// <param name="folder">An empty or existing folder on that drive.</param>
    internal static void SkipUnlessKept(string folder)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no mode.");
        var probe = Path.Combine(folder, "mode");
        File.WriteAllText(probe, "");
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.OtherRead;
        try
        {
            Set(probe, mode);
            Assert.SkipUnless(Of(probe) == mode, "This drive has no modes.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("This drive has no modes.");
        }
        finally
        {
            File.Delete(probe);
        }
    }

    /// <summary>Skips the test on a drive without access lists, such as exFAT.</summary>
    /// <param name="folder">An existing folder on that drive.</param>
    internal static async Task SkipUnlessListsAreKeptAsync(string folder)
    {
        var probe = Path.Combine(folder, "list");
        File.WriteAllText(probe, "");
        var (program, arguments) = OperatingSystem.IsMacOS()
            ? ("chmod", new[] { "+a", "guest deny write", probe })
            : ("setfacl", ["-m", "u:0:r", probe]);
        var (code, _, text) = await ChildTest.TryAsync(program, arguments);
        File.Delete(probe);
        Assert.SkipWhen(
            code != 0 && text.Contains("not supported", StringComparison.OrdinalIgnoreCase),
            "This drive has no access lists."
        );
        Assert.True(code == 0, text);
    }
#pragma warning restore CA1416
}
