namespace QKeyhold.Testing;

/// <summary>Makes symbolic links. The test is skipped where this Windows account may not.</summary>
internal static class Links
{
    internal static void ToFile(string path, string target) =>
        Make(() => File.CreateSymbolicLink(path, target));

    internal static void ToFolder(string path, string target) =>
        Make(() => Directory.CreateSymbolicLink(path, target));

    private static void Make(Action make)
    {
        try
        {
            make();
        }
        catch (IOException e) when (Path.DirectorySeparatorChar == '\\')
        {
            Assert.Skip("This Windows account may not create links: " + e.Message);
        }
    }
}
