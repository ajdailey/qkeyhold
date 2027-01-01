using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// macOS: the menu with the program's name. The toolkit reads it once, after the application is
/// initialized and before the first window is composed, and adds Services, Hide and Quit. A menu set
/// later is not read; its own "About Avalonia" would stay. Changes to the menu it read do show.
/// </summary>
internal static class MacApplicationMenu
{
    private static readonly KeyGesture _quit = new(Key.Q, KeyModifiers.Meta);

    /// <summary>The toolkit's key for Hide Others, and that of the system.</summary>
    private static readonly KeyGesture _wrongHide = new(
        Key.Q,
        KeyModifiers.Meta | KeyModifiers.Alt
    );
    private static readonly KeyGesture _hideOthers = new(
        Key.H,
        KeyModifiers.Meta | KeyModifiers.Alt
    );

    /// <summary>Gives the application its menu. Call while it is initialized.</summary>
    /// <param name="application">The application.</param>
    internal static void Create(Application application) =>
        NativeMenu.SetMenu(application, new NativeMenu());

    /// <summary>
    /// Gives the toolkit's item Quit the program's name, as the toolkit does with Hide, and Hide Others its usual
    /// key.
    /// </summary>
    /// <param name="application">The application, once the toolkit has read the menu.</param>
    internal static void Correct(Application application)
    {
        if (Find(application, _quit) is { } quit)
        {
            quit.Header = Messages.Get(UiText.MacQuit);
        }
        Find(application, _wrongHide)?.Gesture = _hideOthers;
    }

    /// <summary>Puts About and what follows it first. Those of a later window take their place.</summary>
    /// <param name="application">The application.</param>
    /// <param name="about">The item.</param>
    /// <param name="others">What follows it, the same number for each window.</param>
    internal static void SetAbout(
        Application application,
        NativeMenuItem about,
        params IReadOnlyList<NativeMenuItemBase> others
    )
    {
        if (NativeMenu.GetMenu(application) is not { } menu)
        {
            menu = new NativeMenu();
            NativeMenu.SetMenu(application, menu);
        }
        NativeMenuItemBase[] items = [about, .. others];
        if (menu.Items is [NativeMenuItem first, ..] && first.Header == about.Header)
        {
            for (var i = 0; i < items.Length; i++)
            {
                menu.Items.RemoveAt(0);
            }
        }
        for (var i = 0; i < items.Length; i++)
        {
            menu.Items.Insert(i, items[i]);
        }
    }

    private static NativeMenuItem? Find(Application application, KeyGesture keys) =>
        NativeMenu
            .GetMenu(application)
            ?.Items.OfType<NativeMenuItem>()
            .FirstOrDefault(item => keys.Equals(item.Gesture));
}
