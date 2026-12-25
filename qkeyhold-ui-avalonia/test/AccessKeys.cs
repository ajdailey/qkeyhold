using Avalonia.Controls;
using Avalonia.VisualTree;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui.Tests;

/// <summary>Checks that labels have access keys of their own.</summary>
internal static class AccessKeys
{
    /// <summary>The buttons that Enter and Escape reach.</summary>
    private static readonly string[] _exempt =
    [
        Messages.Get(UiText.ButtonOk),
        Messages.Get(UiText.ButtonCancel),
        Messages.Get(UiText.ButtonClose),
    ];

    /// <summary>Checks a menu's items and those of its submenus.</summary>
    internal static void Check(IEnumerable<MenuItem> items)
    {
        var all = items.ToList();
        Check(all.Select(item => Assert.IsType<string>(item.Header)));
        foreach (var item in all.Where(item => item.Items.Count > 0))
        {
            Check(item.Items.OfType<MenuItem>());
        }
    }

    /// <summary>Checks the visible labels and buttons in a dialog or a question.</summary>
    internal static void CheckControls(Control root) =>
        Check(
            root.GetVisualDescendants()
                .OfType<ContentControl>()
                .Where(control =>
                    control is Label or (Button and not HyperlinkButton)
                    && control.IsEffectivelyVisible
                )
                .Where(control => control.Content is not TextBlock)
                .Select(control => control.Content)
                .OfType<string>()
                .Where(text => text.Length > 0 && !_exempt.Contains(text))
        );

    private static void Check(IEnumerable<string> labels)
    {
        var all = labels.ToList();
        Assert.NotEmpty(all);
        Assert.All(all, label => Assert.NotNull(Mnemonics.Key(label)));
        Assert.Equal(all.Count, all.Select(Mnemonics.Key).Distinct().Count());
    }
}
