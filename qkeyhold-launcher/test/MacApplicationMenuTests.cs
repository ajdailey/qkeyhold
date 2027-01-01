using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.Log;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui;
using QKeyhold.Ui.Platform;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The application menu of macOS, in the toolkit's order: it initializes the application, reads its
/// menu and adds its own items, and then lets the application compose its windows. The items come
/// from the toolkit's own code; only the system's menu is missing.
/// </summary>
public sealed class MacApplicationMenuTests
{
    [AvaloniaFact]
    public void The_items_name_the_program_and_have_the_order_of_the_system()
    {
        var application = new QKeyholdApplication { Os = new MacTraits() };
        application.Initialize();
        var menu = NativeMenu.GetMenu(application);
        Assert.NotNull(menu);

        AddToolkitItems(menu);
        application.OnFrameworkInitializationCompleted();
        MacApplicationMenu.SetAbout(
            application,
            new NativeMenuItem("About QKeyhold"),
            new NativeMenuItemSeparator(),
            new NativeMenuItem("Preferences...")
        );

        Assert.Same(menu, NativeMenu.GetMenu(application));
        // The name of Hide is that of Application.Current, which is the one of the tests.
        Assert.Equal(
            [
                "About QKeyhold",
                "-",
                "Preferences...",
                "-",
                "Services",
                "-",
                $"Hide {Application.Current!.Name}",
                "Hide Others",
                "Show All",
                "-",
                "Quit QKeyhold",
            ],
            menu.Items.Select(item => item is NativeMenuItem named ? named.Header : "-")
        );
    }

    /// <summary>The toolkit gives Hide Others the letter of Quit.</summary>
    [AvaloniaFact]
    public void Each_item_of_the_toolkit_has_the_key_of_the_system()
    {
        var application = new QKeyholdApplication { Os = new MacTraits() };
        application.Initialize();
        var menu = NativeMenu.GetMenu(application)!;

        AddToolkitItems(menu);
        application.OnFrameworkInitializationCompleted();

        var items = menu.Items.OfType<NativeMenuItem>().ToList();
        Assert.Equal(KeyGesture.Parse("Cmd+Alt+H"), Keys("Hide Others"));
        Assert.Equal(KeyGesture.Parse("Cmd+H"), Keys($"Hide {Application.Current!.Name}"));
        Assert.Equal(KeyGesture.Parse("Cmd+Q"), Keys("Quit QKeyhold"));

        KeyGesture? Keys(string header) => items.Single(item => item.Header == header).Gesture;
    }

    [AvaloniaFact]
    public void Elsewhere_the_application_has_no_menu()
    {
        var application = new QKeyholdApplication { Os = new LinuxTraits() };

        application.Initialize();
        application.OnFrameworkInitializationCompleted();

        Assert.Null(NativeMenu.GetMenu(application));
    }

    [AvaloniaFact]
    public void The_main_window_puts_About_into_the_menu_that_is_there()
    {
        var menu = new NativeMenu { new NativeMenuItem("mock") };
        NativeMenu.SetMenu(Application.Current!, menu);
        try
        {
            for (var window = 0; window < 2; window++)
            {
                _ = new MainWindow(new MacTraits(), new UiActivity(), NullLoggerFactory.Instance);
            }

            Assert.Same(menu, NativeMenu.GetMenu(Application.Current!));
            Assert.Equal(
                ["About QKeyhold", "-", "Preferences...", "mock"],
                menu.Items.OfType<NativeMenuItem>().Select(item => item.Header)
            );
        }
        finally
        {
            NativeMenu.SetMenu(Application.Current!, null);
        }
    }

    /// <summary>What the toolkit does when it reads the menu.</summary>
    private static void AddToolkitItems(NativeMenu menu)
    {
        var type = typeof(AvaloniaNativePlatformOptions).Assembly.GetType(
            "Avalonia.Native.AvaloniaNativeMenuExporter",
            throwOnError: true
        )!;
        type.GetMethod(
                    "PopulateStandardOSXMenuItems",
                    BindingFlags.Instance | BindingFlags.NonPublic
                )!
            .Invoke(RuntimeHelpers.GetUninitializedObject(type), [menu]);
    }
}
