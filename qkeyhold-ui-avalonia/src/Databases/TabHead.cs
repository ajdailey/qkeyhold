using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>The head of a tab: name, sign of a locked database, and a button to close it.</summary>
internal sealed class TabHead : TabStripItem
{
    private readonly TextBlock _name = new()
    {
        MaxWidth = 200,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };
    private readonly StackPanel _locked;

    /// <summary>Creates the head of a tab.</summary>
    /// <param name="tab">The tab.</param>
    internal TabHead(DatabaseTab tab)
    {
        Tab = tab;
        _locked = Line(
            4,
            new IconView(14, Signs.Lock),
            new TextBlock { Text = Messages.Get(UiText.TabLocked) }
        );
        _locked.Classes.Add("secondary");
        // The keyboard has a command for it.
        var close = new Button { Content = new IconView(12, Signs.Cross), Focusable = false };
        close.Classes.Add("quiet");
        AutomationProperties.SetName(close, Mnemonics.Plain(Messages.Get(UiText.CommandCloseTab)));
        close.Click += (_, _) => CloseRequested?.Invoke();
        Content = Line(8, _name, _locked, close);
        tab.StateChanged += Show;
        Show();
    }

    /// <summary>Raised when the user closes the tab.</summary>
    internal event Action? CloseRequested;

    /// <summary>The tab.</summary>
    internal DatabaseTab Tab { get; }

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(TabStripItem);

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Middle)
        {
            e.Handled = true;
            CloseRequested?.Invoke();
        }
    }

    private static StackPanel Line(double spacing, params Control[] parts)
    {
        var line = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = spacing,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var part in parts)
        {
            part.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(part);
        }
        return line;
    }

    private void Show()
    {
        var header = Tab.Header;
        var isLocked = header.State != TabState.Open;
        _name.Text = header.Name;
        _locked.IsVisible = isLocked;
        AutomationProperties.SetName(
            this,
            isLocked ? $"{header.Name}, {Messages.Get(UiText.TabLocked)}" : header.Name
        );
        ToolTip.SetTip(
            this,
            $"{header.Name}\n{Messages.Format(UiText.UnlockFolder, header.Folder)}"
        );
    }
}
