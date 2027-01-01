using System.Text.Json;

namespace QKeyhold.Launcher.Tests;

/// <summary>THIRD-PARTY-NOTICES.txt names the packages of the bundles, no more and no less.</summary>
public sealed class NoticesTests
{
    private const string _runtime = ".NET runtime";

    /// <summary>The build tool that has the version of the .NET runtime in the bundles.</summary>
    private const string _runtimeTool = "Microsoft.NET.ILLink.Tasks";

    /// <summary>In the lock file and in no bundle. scripts/notices.py has the same list.</summary>
    private static readonly string[] _notShipped =
    [
        // Part of the build.
        "Avalonia.BuildServices",
        _runtimeTool,
        // For browsers.
        "HarfBuzzSharp.NativeAssets.WebAssembly",
        "SkiaSharp.NativeAssets.WebAssembly",
    ];

    /// <summary>In the program without a package. scripts/notices.py has the same list.</summary>
    private static readonly (string Name, string Version)[] _noPackage =
    [
        ("Tabler Icons", "3.65.0"),
    ];

    [Fact]
    public void The_notices_name_each_package_of_the_bundles()
    {
        var locked = Locked();
        var shipped = locked
            .Where(package => !_notShipped.Contains(package.Name))
            .Concat(_noPackage)
            .Append((_runtime, locked.Single(package => package.Name == _runtimeTool).Version));

        Assert.Equal(shipped.Order(), Named().Order());
    }

    /// <summary>One that has gone could hide a package of that name that ships later.</summary>
    [Fact]
    public void Each_package_left_out_is_in_the_lock_file() =>
        Assert.Empty(_notShipped.Except(Locked().Select(package => package.Name)));

    private static HashSet<(string Name, string Version)> Locked()
    {
        using var file = JsonDocument.Parse(Read("locks", "qkeyhold-launcher.json"));
        return
        [
            .. file
                .RootElement.GetProperty("dependencies")
                .EnumerateObject()
                .SelectMany(target => target.Value.EnumerateObject())
                .Where(package => package.Value.GetProperty("type").GetString() != "Project")
                .Select(package =>
                    (package.Name, package.Value.GetProperty("resolved").GetString()!)
                ),
        ];
    }

    /// <summary>The list before the first text, which can have lines like it.</summary>
    private static IEnumerable<(string Name, string Version)> Named() =>
        Read("THIRD-PARTY-NOTICES.txt")
            .Split('\n')
            .TakeWhile(line => !line.StartsWith("===", StringComparison.Ordinal))
            .Where(line => line.StartsWith("- ", StringComparison.Ordinal))
            .Select(line => (line[2..line.LastIndexOf(' ')], line[(line.LastIndexOf(' ') + 1)..]));

    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([AppContext.BaseDirectory, .. path]));
}
