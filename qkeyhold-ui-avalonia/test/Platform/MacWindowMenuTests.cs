using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Tests.Platform;

/// <summary>The Window menu of macOS. Only the system's menu is missing.</summary>
public sealed class MacWindowMenuTests : IDisposable
{
    private readonly WindowFixture _fixture = new(new MacTraits());

    private MainWindow Window => _fixture.Window;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public void It_is_left_of_Help()
    {
        var bar = NativeMenu.GetMenu(Window)!.Items.OfType<NativeMenuItem>().ToList();

        Assert.Equal(["Window", "Help"], bar.TakeLast(2).Select(item => item.Header));
        Assert.Equal(
            ["Minimize", "Zoom", "-", "Bring All to Front"],
            bar[^2].Menu!.Items.OfType<NativeMenuItem>().Select(item => item.Header)
        );
        Assert.Equal(new KeyGesture(Key.M, KeyModifiers.Meta), Item("Minimize").Gesture);
    }

    [AvaloniaFact]
    public void Minimize_and_Zoom_change_the_window()
    {
        Click("Zoom");
        Assert.Equal(WindowState.Maximized, Window.WindowState);
        Click("Zoom");
        Assert.Equal(WindowState.Normal, Window.WindowState);

        Click("Minimize");

        Assert.Equal(WindowState.Minimized, Window.WindowState);
    }

    /// <summary>The system has both gray there.</summary>
    [AvaloniaFact]
    public void Full_screen_has_neither()
    {
        Window.WindowState = WindowState.FullScreen;
        Assert.False(Item("Minimize").IsEnabled);
        Assert.False(Item("Zoom").IsEnabled);

        Window.WindowState = WindowState.Normal;

        Assert.True(Item("Minimize").IsEnabled);
        Assert.True(Item("Zoom").IsEnabled);
    }

    /// <summary>The window that was in front stays in front, and a minimized one stays so.</summary>
    [AvaloniaFact]
    public void Bring_All_to_Front_activates_every_window_that_shows()
    {
        Window.ShowText("first", "", atEnd: false);
        Window.ShowText("second", "", atEnd: false);
        var (first, second) = (Window.OwnedWindows[0], Window.OwnedWindows[1]);
        first.WindowState = WindowState.Minimized;
        // What the windows are told later.
        Dispatcher.UIThread.RunJobs();
        var activated = new List<Window>();
        foreach (var each in new[] { Window, first, second })
        {
            each.PlatformImpl!.Activated += () => activated.Add(each);
        }

        Click("Bring All to Front");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(2, activated.Count);
        Assert.Contains(Window, activated);
        Assert.Contains(second, activated);
        foreach (var owned in Window.OwnedWindows.ToList())
        {
            owned.Close();
        }
    }

    private NativeMenuItem Item(string header) =>
        NativeMenu
            .GetMenu(Window)!
            .Items.OfType<NativeMenuItem>()
            .Single(item => item.Header == "Window")
            .Menu!.Items.OfType<NativeMenuItem>()
            .Single(item => item.Header == header);

    private void Click(string header) =>
        ((INativeMenuItemExporterEventsImplBridge)Item(header)).RaiseClicked();
}
