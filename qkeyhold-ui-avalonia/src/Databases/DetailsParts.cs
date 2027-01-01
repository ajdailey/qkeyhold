using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>The parts of one entry, in one column or two.</summary>
internal sealed class DetailsParts : Panel
{
    private const double _gap = 24;

    private readonly StackPanel _top = Stack();
    private readonly StackPanel _first = Stack();
    private readonly StackPanel _second = Stack();

    /// <summary>Creates the parts.</summary>
    /// <param name="details">What they show.</param>
    internal DetailsParts(DetailsForm details)
    {
        Margin = new Thickness(12);
        Children.AddRange([_top, _first, _second]);
        AddTitle(details);
        AddLine(UiText.ColumnUserName, details.UserName);
        if (details.HasPassword)
        {
            AddLine(UiText.DetailsPassword, ShownText.Hidden);
        }
        AddText(_first, UiText.ColumnAddress, details.Address);
        if (details.Expires.Length > 0)
        {
            _first.Children.Add(
                Part(UiText.DetailsExpires, Cell(new ShownText(details.Expires), details.IsExpired))
            );
        }
        AddText(_second, UiText.DetailsNotes, details.Notes);
        AddTags(details.Tags);
        AddList(UiText.DetailsFields, details.Fields.Select(field => (Control)Cell(field.Name)));
        AddList(UiText.DetailsAttachments, details.Attachments.Select(Attachment));
        if (details.More.Length > 0)
        {
            _second.Children.Add(Wrapped(details.More, "secondary"));
        }
    }

    /// <summary>Whether there are two columns.</summary>
    internal bool IsWide
    {
        get;
        set
        {
            field = value;
            InvalidateMeasure();
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = availableSize.Width;
        var free = new Size(
            IsWide ? Math.Max(0, (width - _gap) / 2) : width,
            double.PositiveInfinity
        );
        _top.Measure(new Size(width, double.PositiveInfinity));
        _first.Measure(free);
        _second.Measure(free);
        var (first, second) = (_first.DesiredSize.Height, _second.DesiredSize.Height);
        return new Size(
            0,
            _top.DesiredSize.Height
                + _top.Spacing
                + (IsWide ? Math.Max(first, second) : first + _first.Spacing + second)
        );
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = finalSize.Width;
        _top.Arrange(new Rect(0, 0, width, _top.DesiredSize.Height));
        var top = _top.DesiredSize.Height + _top.Spacing;
        var column = IsWide ? Math.Max(0, (width - _gap) / 2) : width;
        _first.Arrange(new Rect(0, top, column, _first.DesiredSize.Height));
        _second.Arrange(
            IsWide
                ? new Rect(column + _gap, top, column, _second.DesiredSize.Height)
                : new Rect(
                    0,
                    top + _first.DesiredSize.Height + _first.Spacing,
                    column,
                    _second.DesiredSize.Height
                )
        );
        return finalSize;
    }

    private static StackPanel Stack() => new() { Spacing = 12 };

    private static TextBlock Wrapped(string text, string? look = null)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (look is not null)
        {
            block.Classes.Add(look);
        }
        return block;
    }

    private static TextCell Cell(ShownText text, bool isExpired = false)
    {
        var cell = new TextCell();
        cell.Show(text, isExpired);
        return cell;
    }

    private static StackPanel Part(UiText label, Control content)
    {
        var name = Wrapped(Messages.Get(label), "secondary");
        name.Classes.Add("label");
        return new StackPanel { Spacing = 2, Children = { name, content } };
    }

    private static Control Attachment(DetailsAttachment attachment)
    {
        var size = Wrapped(attachment.Size, "secondary");
        size.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(size, Dock.Right);
        var sign = new IconView(16, Signs.Clip) { Margin = new Thickness(0, 0, 6, 0) };
        return new DockPanel
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Children = { sign, size, Cell(attachment.Name) },
        };
    }

    private void AddTitle(DetailsForm details)
    {
        var title = Cell(details.Title, details.IsExpired);
        title.Classes.Add("heading");
        title.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(title, 1);
        var icon = new IconView(20, StandardIcons.Picture(details.Icon))
        {
            Margin = new Thickness(0, 0, 8, 0),
        };
        _top.Children.Add(new DockPanel { Children = { icon, title } });
        AddMark(_top, title);
    }

    private void AddLine(UiText label, ShownText text)
    {
        if (text.Text.Length > 0)
        {
            var cell = Cell(text);
            var part = Part(label, cell);
            AddMark(part, cell);
            _first.Children.Add(part);
        }
    }

    /// <summary>A text that can take several lines.</summary>
    private static void AddText(StackPanel column, UiText label, ShownText text)
    {
        if (text.Text.Length == 0)
        {
            return;
        }
        if (text.IsHidden)
        {
            column.Children.Add(Part(label, Cell(text)));
            return;
        }
        var part = Part(label, new NotesView(text.Text));
        if (text.Marked is { } marked)
        {
            part.Children.Add(
                Wrapped(Messages.Format(UiText.HiddenCharacters, marked), "secondary")
            );
        }
        column.Children.Add(part);
    }

    private void AddTags(IReadOnlyList<ShownText> tags)
    {
        if (tags.Count == 0)
        {
            return;
        }
        var panel = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var tag in tags)
        {
            var box = new Border { Child = Cell(tag) };
            box.Classes.Add("tag");
            panel.Children.Add(box);
        }
        _second.Children.Add(Part(UiText.DetailsTags, panel));
    }

    private void AddList(UiText label, IEnumerable<Control> items)
    {
        var list = new StackPanel { Spacing = 4 };
        list.Children.AddRange(items);
        if (list.Children.Count > 0)
        {
            _second.Children.Add(Part(label, list));
        }
    }

    private static void AddMark(StackPanel part, TextCell cell)
    {
        if (cell.MarkText() is { } mark)
        {
            part.Children.Add(Wrapped(mark, "secondary"));
        }
    }
}
