using System.Reflection;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using Assembly = System.Reflection.Assembly;

namespace QKeyhold.Launcher.Tests;

/// <summary>The rules in <c>docs/architecture-rules.md</c>.</summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly _core = Shipped.Core;

    private static readonly Assembly _app = Shipped.App;

    private static readonly Assembly _ui = Shipped.Ui;

    private static readonly Assembly[] _shipped = Shipped.All;

    private static readonly Architecture _architecture = new ArchLoader()
        .LoadAssemblies(_shipped)
        .Build();

    [Fact]
    public void Core_and_app_reference_no_toolkit_assembly()
    {
        var references = _core
            .GetReferencedAssemblies()
            .Concat(_app.GetReferencedAssemblies())
            .Select(reference => reference.Name!);

        Assert.DoesNotContain(references, name =>
            name.StartsWith("Avalonia", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Core_depends_on_no_other_module() =>
        Check(
            Types()
                .That()
                .ResideInAssembly(_core)
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(@"^QKeyhold\.(App|Crypto|Kdbx|Tool|Ui|Launcher)(\.|$)")
        );

    [Fact]
    public void App_does_not_depend_on_the_view_or_the_launcher() =>
        Check(
            Types()
                .That()
                .ResideInAssembly(_app)
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(@"^QKeyhold\.(Crypto|Kdbx|Tool|Ui|Launcher)(\.|$)")
        );

    /// <summary>The modules of ours and the packages each may name, besides .NET's own.</summary>
    [Fact]
    public void The_reader_uses_core_only()
    {
        Assert.Equal(["QKeyhold.Core"], References(Shipped.Kdbx));
        Assert.Equal(
            ["QKeyhold.Core", "QKeyhold.Crypto", "QKeyhold.Kdbx"],
            References(Shipped.Tool)
        );
    }

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => !name.StartsWith("System.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    [Fact]
    public void The_view_does_not_depend_on_controllers() =>
        Check(
            Types()
                .That()
                .ResideInAssembly(_ui)
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(@"^QKeyhold\.App\.Controller(\.|$)")
        );

    /// <summary>Another program can then take the folder as it is.</summary>
    [Fact]
    public void The_secret_field_stands_alone() =>
        Check(
            Types()
                .That()
                .ResideInNamespace("QKeyhold.Ui.Secrets")
                .Should()
                .NotDependOnAnyTypesThat()
                .ResideInNamespaceMatching(
                    @"^QKeyhold\.(?!(Core\.(Security|Util\.Os)|Ui\.Secrets)$)"
                )
        );

    [Fact]
    public void Only_the_os_seam_reads_the_operating_system() =>
        Check(
            Types()
                .That()
                .ResideInNamespaceMatching(@"^QKeyhold\.")
                .And()
                .DoNotResideInNamespace("QKeyhold.Core.Util.Os")
                .Should()
                .NotDependOnAnyTypesThat()
                .HaveFullNameMatching(
                    @"^System\.(OperatingSystem|Runtime\.InteropServices\.RuntimeInformation)$"
                )
        );

    [Fact]
    public void Only_the_ui_dispatcher_posts_to_the_ui_thread() =>
        Check(
            Types()
                .That()
                .ResideInNamespaceMatching(@"^QKeyhold\.")
                .And()
                .AreNot(typeof(Ui.AvaloniaUiDispatcher))
                .Should()
                .NotDependOnAnyTypesThat()
                .HaveFullNameMatching(@"^Avalonia\.Threading\.Dispatcher$")
        );

    [Fact]
    public void Native_calls_stay_in_platform_namespaces()
    {
        var outside = _shipped
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !IsPlatformNamespace(type.Namespace))
            .SelectMany(type => type.GetMethods(Shipped.Declared))
            .Where(method => method.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            .Select(method => $"{method.DeclaringType}.{method.Name}");

        Assert.Empty(outside);
    }

    [Theory]
    [InlineData("QKeyhold.Core.Util.Os", true)]
    [InlineData("QKeyhold.Shell.Platform", true)]
    [InlineData("QKeyhold.Shell", false)]
    [InlineData("QKeyhold.PlatformNotes", false)]
    public void A_platform_namespace_is_named_by_its_last_part(string name, bool expected) =>
        Assert.Equal(expected, IsPlatformNamespace(name));

    private static bool IsPlatformNamespace(string? name) =>
        name is not null
        && (
            name == "QKeyhold.Core.Util.Os" || name.EndsWith(".Platform", StringComparison.Ordinal)
        );

    private static void Check(IArchRule rule) => rule.Check(_architecture);
}
