using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>The recent files with a button to open another one.</summary>
internal sealed class StartPane : Border
{
    /// <summary>The number of the icon of a locked file.</summary>
    private const int _fileIcon = 52;

    private readonly StackPanel _files = new();
    private readonly TextBlock _heading = new()
    {
        Text = Messages.Get(UiText.RecentTitle),
        Margin = new Thickness(12, 0, 12, 8),
    };

    /// <summary>Creates a pane without files.</summary>
    internal StartPane()
    {
        _heading.Classes.Add("heading");
        Open = new Button
        {
            Content = Messages.Get(UiText.CommandOpen),
            Margin = new Thickness(12, 12, 12, 0),
        };
        Open.Click += (_, _) => OpenRequested?.Invoke();
        Classes.Add("pane");
        Child = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new StackPanel
            {
                Margin = new Thickness(0, 12),
                Children = { _heading, _files, Open },
            },
        };
        Show([]);
    }

    /// <summary>Raised with the place of the file the user chooses.</summary>
    internal event Action<int>? Chosen;

    /// <summary>Raised when the user wants to open another file.</summary>
    internal event Action? OpenRequested;

    /// <summary>The button to open another file.</summary>
    internal Button Open { get; }

    /// <summary>The buttons of the files.</summary>
    internal IEnumerable<Button> Files => _files.Children.OfType<Button>();

    /// <summary>Shows the files.</summary>
    /// <param name="files">The files, the last one opened first.</param>
    internal void Show(IReadOnlyList<RecentFile> files)
    {
        _heading.IsVisible = files.Count > 0;
        _files.Children.Clear();
        for (var i = 0; i < files.Count; i++)
        {
            _files.Children.Add(Create(files[i], i));
        }
    }

    private Button Create(RecentFile file, int index)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Line(file.Name));
        if (file.Folder is not null)
        {
            var folder = Line(file.Folder);
            folder.Classes.Add("secondary");
            text.Children.Add(folder);
        }
        var icon = new IconView(16, StandardIcons.Picture(_fileIcon))
        {
            Margin = new Thickness(0, 0, 8, 0),
        };
        var button = new Button { Content = new DockPanel { Children = { icon, text } } };
        button.Classes.Add("recent");
        var name = file.Folder is null ? file.Name : $"{file.Name}, {file.Folder}";
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => Chosen?.Invoke(index);
        return button;
    }

    private static TextBlock Line(string text) =>
        new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
}
