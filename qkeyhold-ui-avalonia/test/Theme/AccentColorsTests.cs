using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;
using QKeyhold.Ui.Tests.Databases;
using QKeyhold.Ui.Theme;

namespace QKeyhold.Ui.Tests.Theme;

/// <summary>Texts with and on the accent color of the desktop, which can be any color, in the real windows.</summary>
public sealed class AccentColorsTests : IDisposable
{
    private readonly DatabaseFixture _fixture = new();

    /// <summary>The orange of Ubuntu, yellow, dark blue, and the usual blue, in both themes.</summary>
    public static TheoryData<string, bool> Accents =>
        new MatrixTheoryData<string, bool>(
            ["#E95420", "#FFD800", "#00006B", "#0078D7", "#FFFFFF", "#000000"],
            [false, true]
        );

    public void Dispose()
    {
        _fixture.Dispose();
        AccentColors.Apply(
            Application.Current!,
            Application.Current!.PlatformSettings!.GetColorValues().AccentColor1
        );
    }

    [AvaloniaTheory]
    [MemberData(nameof(Accents))]
    public async Task Every_text_of_the_windows_can_be_read(string accent, bool isDark)
    {
        Apply(accent, isDark);
        await _fixture.Open(MockContent.Personal());
        _fixture.Window.ShowWarningMarker(true);
        // A selected group, and a selected entry that has expired.
        _fixture.Click(_fixture.Groups.Lines.First(line => line.Index == 0));
        var expired = Array.IndexOf(_fixture.Titles(), "Tax portal");
        _fixture.Click(_fixture.Entries.Lines.First(line => line.Index == expired));
        await _fixture.Details("tax.example.com");
        var texts = Check(_fixture.Window);
        Assert.Contains(Messages.Get(UiText.StatusWarnings), texts);
        Assert.Contains(Messages.Get(UiText.EntryExpired), texts);

        _fixture.Run(CommandId.About);
        await Wait.Until(() => _fixture.Window.OwnedWindows is [AboutDialog { IsVisible: true }]);
        var about = _fixture.Window.OwnedWindows[0];
        Assert.Contains(texts = Check(about), text =>
            text.StartsWith("https://", StringComparison.Ordinal)
        );
        about.Close();

        _fixture.Run(CommandId.Preferences);
        await Wait.Until(() =>
            _fixture.Window.OwnedWindows is [Ui.Dialogs.PreferencesDialog { IsVisible: true }]
        );
        var dialog = _fixture.Window.OwnedWindows[0];
        var box = dialog.FindControl<ComboBox>("IdleBox")!;
        Assert.Contains(
            Messages.Get(UiText.ButtonOk).Replace("_", "", StringComparison.Ordinal),
            Check(dialog)
        );
        box.IsDropDownOpen = true;
        dialog.UpdateLayout();
        var list = box.GetVisualDescendants().OfType<Popup>().Single().Child!;
        Assert.Contains(box.GetRealizedContainers(), item =>
            item is ComboBoxItem { IsSelected: true }
        );
        Assert.NotEmpty(Check(list));
        dialog.Close();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Accents))]
    public async Task The_forms_and_what_the_mouse_changes_can_be_read(string accent, bool isDark)
    {
        Apply(accent, isDark);
        await _fixture.Choose(_fixture.Write("mock.kdbx", MockContent.Personal()));
        _fixture.Tab.Ask(new QuestionForm("mock", UiText.ButtonGoOn, UiText.ButtonCancel), _ =>
        { });
        _fixture.Layout();
        Assert.Contains("mock", Check(_fixture.Window));
        _fixture.Tab.CloseQuestion();

        var (window, pane) = (Color("SystemRegionColor"), Color("SystemChromeMediumLowColor"));
        foreach (
            var key in new[]
            {
                "HyperlinkButtonForeground",
                "HyperlinkButtonForegroundPointerOver",
                "HyperlinkButtonForegroundPressed",
                "HyperlinkButtonForegroundVisited",
                "HyperlinkButtonForegroundVisitedPointerOver",
                "HyperlinkButtonForegroundVisitedPressed",
                "TextControlButtonForegroundPointerOver",
                "AccentTextBrush",
            }
        )
        {
            CanBeRead(key, Brush(key), window);
            CanBeRead(key, Brush(key), pane);
        }
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            var key = $"AccentButtonForeground{state}";
            CanBeRead(key, Brush(key), Brush($"AccentButtonBackground{state}"));
            key = $"CheckBoxCheckGlyphForegroundChecked{state}";
            CanBeRead(key, Brush(key), Brush($"CheckBoxCheckBackgroundFillChecked{state}"));
        }
        CanBeRead(
            "button in a field",
            Brush("TextControlButtonForegroundPressed"),
            Brush("TextControlButtonBackgroundPressed")
        );
        foreach (
            var key in new[]
            {
                "TextControlSelectionHighlightColor",
                "ComboBoxItemBackgroundSelectedPointerOver",
                "ComboBoxItemBackgroundSelectedPressed",
                "ComboBoxBackgroundUnfocused",
            }
        )
        {
            CanBeRead(key, Color("SystemBaseHighColor"), Brush(key));
        }
    }

    [AvaloniaFact]
    public void A_change_of_the_desktop_counts_at_once()
    {
        var settings = Application.Current!.PlatformSettings!;
        var before = settings.GetColorValues();
        var yellow = before with { AccentColor1 = Avalonia.Media.Color.Parse("#FFD800") };
        // What the class of each system calls.
        var change = typeof(DefaultPlatformSettings).GetMethod(
            "OnColorValuesChanged",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;

        change.Invoke(settings, [yellow]);

        Assert.Equal(yellow.AccentColor1, Brush("AccentButtonBackground"));
        Assert.Equal(Colors.Black, Brush("AccentButtonForeground"));
        change.Invoke(settings, [before]);
        Assert.NotEqual(yellow.AccentColor1, Brush("AccentButtonBackground"));
    }

    /// <summary>The user keeps the color of the desktop where it can be read.</summary>
    [AvaloniaFact]
    public void A_color_that_can_be_read_stays()
    {
        Apply("#00006B", isDark: false);
        Assert.Equal(Avalonia.Media.Color.Parse("#00006B"), Brush("HyperlinkButtonForeground"));
        Assert.Equal(Avalonia.Media.Color.Parse("#00006B"), Brush("AccentButtonBackground"));
        Assert.Equal(Colors.White, Brush("AccentButtonForeground"));

        // White has 4.4986 on it: black would be a surprise.
        Apply("#0078D7", isDark: false);
        Assert.Equal(Colors.White, Brush("AccentButtonForeground"));
        Assert.Equal(Colors.White, Brush("CheckBoxCheckGlyphForegroundChecked"));

        Apply("#FFD800", isDark: true);
        Assert.Equal(Avalonia.Media.Color.Parse("#FFD800"), Brush("HyperlinkButtonForeground"));
        Assert.Equal(Colors.Black, Brush("AccentButtonForeground"));
    }

    private static void Apply(string accent, bool isDark)
    {
        Application.Current!.RequestedThemeVariant = isDark
            ? ThemeVariant.Dark
            : ThemeVariant.Light;
        AccentColors.Apply(Application.Current, Avalonia.Media.Color.Parse(accent));
    }

    private static Color Color(string key) => (Color)Find(key);

    private static Color Brush(string key) => ((ISolidColorBrush)Find(key)).Color;

    private static object Find(string key)
    {
        var application = Application.Current!;
        Assert.True(application.TryGetResource(key, application.ActualThemeVariant, out var value));
        return value!;
    }

    /// <summary>Compares every text that shows with what is behind it, and returns the texts.</summary>
    private static List<string> Check(Visual root)
    {
        (root as Window)?.UpdateLayout();
        var texts = new List<string>();
        foreach (var each in root.GetVisualDescendants().OfType<Control>().Prepend((Control)root))
        {
            if (
                !each.IsEffectivelyVisible
                || !each.IsEffectivelyEnabled
                || each.Bounds.Width == 0
                || each.Opacity < 1
            )
            {
                continue;
            }
            var (text, color) = each switch
            {
                TextBlock { Text.Length: > 0 } block => (block.Text, block.Foreground),
                TextPresenter { Text.Length: > 0 } box => (box.Text, box.Foreground),
                IconView { Picture: not null } => ("icon", TextElement.GetForeground(each)),
                _ => ("", null),
            };
            if (color is ISolidColorBrush brush)
            {
                var ground = Behind(each);
                CanBeRead(text, Contrast.Over(brush.Color, ground, brush.Opacity), ground);
                texts.Add(text);
            }
        }
        return texts;
    }

    private static Color Behind(Visual control)
    {
        var ground = Color("SystemRegionColor");
        foreach (var each in control.GetVisualAncestors().Reverse().Append(control))
        {
            var brush = each switch
            {
                Border border => border.Background,
                Panel panel => panel.Background,
                ContentPresenter presenter => presenter.Background,
                TextBlock block => block.Background,
                _ => null,
            };
            if (brush is ISolidColorBrush solid)
            {
                ground = Contrast.Over(solid.Color, ground, solid.Opacity);
            }
        }
        return ground;
    }

    private static void CanBeRead(string what, Color text, Color ground) =>
        Assert.True(
            Contrast.Between(text, ground) >= Contrast.Text,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{what}: {text} on {ground} has {Contrast.Between(text, ground):F2}"
            )
        );
}
