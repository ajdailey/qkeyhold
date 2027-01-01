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
    private readonly Dictionary<FieldPlace, FieldRow> _rows = [];
    private readonly Action<FieldPlace> _copy;
    private readonly Action<FieldPlace> _show;

    /// <summary>Creates the parts.</summary>
    /// <param name="details">What they show.</param>
    /// <param name="copy">Copies a field.</param>
    /// <param name="show">Shows a hidden field or hides it again.</param>
    internal DetailsParts(DetailsForm details, Action<FieldPlace> copy, Action<FieldPlace> show)
    {
        (_copy, _show) = (copy, show);
        Margin = new Thickness(12);
        Children.AddRange([_top, _first, _second]);
        AddTitle(details);
        AddField(_first, FieldKind.UserName, UiText.ColumnUserName, details.UserName);
        if (details.HasPassword)
        {
            AddField(_first, FieldKind.Password, UiText.DetailsPassword, ShownText.Hidden);
        }
        AddField(_first, FieldKind.Address, UiText.ColumnAddress, details.Address);
        if (details.Expires.Length > 0)
        {
            _first.Children.Add(
                Part(UiText.DetailsExpires, Cell(new ShownText(details.Expires), details.IsExpired))
            );
        }
        AddField(_second, FieldKind.Notes, UiText.DetailsNotes, details.Notes);
        AddTags(details.Tags);
        AddList(UiText.DetailsFields, details.Fields.Count, i => Field(details.Fields[i], i));
        AddList(UiText.DetailsAttachments, details.Attachments.Count, i =>
            Attachment(details.Attachments[i])
        );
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
        return new StackPanel { Spacing = 2, Children = { Label(label), content } };
    }

    private static TextBlock Label(UiText label)
    {
        var name = Wrapped(Messages.Get(label), "secondary");
        name.Classes.Add("label");
        name.VerticalAlignment = VerticalAlignment.Center;
        return name;
    }

    private static DockPanel Attachment(DetailsAttachment attachment)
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

    /// <summary>The row of a field, or null when the entry shows none.</summary>
    internal FieldRow? Row(FieldPlace place) => _rows.GetValueOrDefault(place);

    /// <summary>Hides and clears a value that shows.</summary>
    internal void HideValue()
    {
        foreach (var row in _rows.Values)
        {
            row.HideValue();
        }
    }

    private void AddField(StackPanel column, FieldKind kind, UiText label, ShownText text)
    {
        // A text of characters nobody can see shows nothing but its mark.
        if (text.Text.Length > 0 || text.Marked is not null)
        {
            column.Children.Add(Row(new FieldPlace(kind), Label(label), text));
        }
    }

    private FieldRow Field(DetailsField field, int index)
    {
        var name = Cell(field.Name);
        name.Classes.Add("secondary");
        return Row(new FieldPlace(FieldKind.Other, index), name, field.Value);
    }

    private FieldRow Row(FieldPlace place, Control name, ShownText text)
    {
        // A text of one line has its tooltip, others can take several lines.
        Control value =
            text.IsHidden || place.Kind == FieldKind.UserName
                ? Cell(text)
                : new NotesView(text.Text);
        var row = new FieldRow(
            name,
            value,
            text.IsHidden,
            isLong: place.Kind == FieldKind.Notes,
            () => _copy(place),
            () => _show(place)
        );
        if (text.Marked is { } marked)
        {
            row.Children.Add(
                new NotesView(Messages.Format(UiText.HiddenCharacters, marked), "secondary")
            );
        }
        _rows.Add(place, row);
        return row;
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

    private void AddList(UiText label, int count, Func<int, Control> create)
    {
        if (count > 0)
        {
            _second.Children.Add(Part(label, new LazyStack(count, create) { Spacing = 8 }));
        }
    }

    private static void AddMark(StackPanel part, TextCell cell)
    {
        if (cell.MarkText() is { } mark)
        {
            part.Children.Add(new NotesView(mark, "secondary"));
        }
    }
}
