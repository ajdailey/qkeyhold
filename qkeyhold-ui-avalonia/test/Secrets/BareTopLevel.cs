using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.Embedding;
using Avalonia.Controls.Primitives;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>A top level that is no window, as an application inside another one has.</summary>
internal sealed class BareTopLevel : IDisposable
{
    /// <summary>Gives its part of the platform; never shown.</summary>
    private readonly Window _window = new();

    internal BareTopLevel(Control content)
    {
        Root = (EmbeddableControlRoot)
            Activator.CreateInstance(typeof(EmbeddableControlRoot), Platform(_window))!;
        Root.Content = content;
        Root.Prepare();
    }

    internal EmbeddableControlRoot Root { get; }

    public void Dispose()
    {
        Root.Content = null;
        Root.Dispose();
    }

    /// <summary>A popup with a window of its own; the headless platform draws popups into the window.</summary>
    internal static PopupRoot CreatePopup(TopLevel parent) =>
        (PopupRoot)Activator.CreateInstance(typeof(PopupRoot), parent, Platform(new Window()))!;

    /// <summary>The platform's side of a window, which the toolkit hides from other assemblies.</summary>
    internal static object Platform(TopLevel window) =>
        typeof(TopLevel)
            .GetProperty(
                "PlatformImpl",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            )!
            .GetValue(window)!;
}
