using System.Reflection;

namespace QKeyhold.Launcher.Tests;

/// <summary>The assemblies of the program.</summary>
internal static class Shipped
{
    /// <summary>The members a type declares itself.</summary>
    internal const BindingFlags Declared =
        BindingFlags.DeclaredOnly
        | BindingFlags.Static
        | BindingFlags.Instance
        | BindingFlags.Public
        | BindingFlags.NonPublic;

    internal static readonly Assembly Core = typeof(Core.Util.Os.OsTraits).Assembly;

    internal static readonly Assembly App = typeof(App.Cli.CommandLine).Assembly;

    internal static readonly Assembly Ui = typeof(Ui.MainWindow).Assembly;

    internal static readonly Assembly Launcher = typeof(Program).Assembly;

    internal static readonly Assembly[] All = [Core, App, Ui, Launcher];
}
