using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Icons;

namespace QKeyhold.Ui.Databases;

/// <summary>The groups of a database as a tree.</summary>
internal sealed class GroupTree : RowPanel<GroupRow>
{
    /// <summary>Raised with the row of a group to open or close.</summary>
    internal event Action<int>? Toggled;

    /// <summary>Raised with the row of a group to go to the one it is in.</summary>
    internal event Action<int>? Left;

    /// <summary>Opens or closes a group.</summary>
    /// <param name="index">Its row.</param>
    internal void Toggle(int index) => Toggled?.Invoke(index);

    private protected override RowView Create() => new GroupLine();

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var isLeft = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
        if (
            isLeft
            && IndexAt(e.GetPosition(this)) is { } index
            && Lines.FirstOrDefault(line => line.Index == index)
                is GroupLine { HasGroups: true } line
            && (line.IsOnSign(e.GetPosition(line)) || e.ClickCount == 2)
        )
        {
            e.Handled = true;
            TakeFocus();
            Toggle(index);
            return;
        }
        base.OnPointerPressed(e);
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (
            e is { Handled: false, KeyModifiers: KeyModifiers.None, Key: Key.Left or Key.Right }
            && SelectedIndex >= 0
        )
        {
            e.Handled = true;
            Step(SelectedIndex, isInward: e.Key == Key.Right);
        }
        base.OnKeyDown(e);
    }

    /// <summary>Opens a group or goes into it; closes it or goes to the one it is in.</summary>
    private void Step(int index, bool isInward)
    {
        var row = Rows![index];
        if (row.HasGroups && row.IsExpanded != isInward)
        {
            Toggle(index);
        }
        else if (isInward && row.HasGroups)
        {
            Choose(index + 1);
        }
        else if (!isInward && row.Level > 0)
        {
            Left?.Invoke(index);
        }
    }
}

/// <summary>The line of a group.</summary>
internal sealed class GroupLine : RowView<GroupRow>
{
    private const double _indent = 16;
    private const double _sign = 16;
    private const double _gap = 6;

    /// <summary>What stays for the name at least; deeper groups get no more indent.</summary>
    private const double _name = 72;

    private readonly IconView _toggle = new(12);
    private readonly IconView _icon = new(16);
    private readonly TextCell _text = new();
    private readonly TextBlock _count = new();
    private int _level;

    /// <summary>Creates an empty line.</summary>
    internal GroupLine()
    {
        _count.Classes.Add("secondary");
        Children.AddRange([_toggle, _icon, _text, _count]);
    }

    /// <summary>Whether it has subgroups.</summary>
    internal bool HasGroups { get; private set; }

    /// <summary>Whether they show.</summary>
    internal bool IsExpanded { get; private set; }

    /// <inheritdoc/>
    internal override string Spoken =>
        Index < 0
            ? ""
            : string.Join(
                ", ",
                new[]
                {
                    _text.Spoken,
                    IsExpired ? Messages.Get(UiText.EntryExpired) : null,
                    Entries(Number),
                    Messages.Format(UiText.GroupLevel, _level + 1),
                }.Where(part => part is not null)
            );

    private int Number { get; set; }

    private bool IsExpired { get; set; }

    /// <summary>A number of entries in words.</summary>
    internal static string Entries(int number) =>
        number == 1
            ? Messages.Get(UiText.StatusOneEntry)
            : Messages.Format(UiText.StatusEntries, number);

    /// <summary>Whether a place is on the sign that opens the group.</summary>
    internal bool IsOnSign(Point place) =>
        HasGroups && place.X >= _toggle.Bounds.Left - 4 && place.X <= _toggle.Bounds.Right + 4;

    /// <inheritdoc/>
    internal override void Clear()
    {
        base.Clear();
        _text.Clear();
        (_count.Text, _icon.Picture) = (null, null);
        (_level, Number, HasGroups, IsExpanded, IsExpired) = (0, 0, false, false, false);
    }

    private protected override void Show(GroupRow row)
    {
        _text.Show(row.Name, row.IsExpired);
        _icon.Picture = StandardIcons.Picture(row.Icon);
        _count.Text = row.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _toggle.Picture = row.IsExpanded ? Signs.Open : Signs.Closed;
        _toggle.IsVisible = row.HasGroups;
        (_level, Number, HasGroups, IsExpanded, IsExpired) = (
            row.Level,
            row.Count,
            row.HasGroups,
            row.IsExpanded,
            row.IsExpired
        );
        InvalidateMeasure();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        _toggle.Measure(availableSize);
        _icon.Measure(availableSize);
        _count.Measure(availableSize);
        _text.Measure(new Size(NameWidth(availableSize.Width), availableSize.Height));
        return availableSize;
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = Start(finalSize.Width);
        Place(_toggle, x + 2, _toggle.Width, finalSize.Height);
        x += _sign + 2;
        Place(_icon, x, _icon.Width, finalSize.Height);
        Place(_text, x + _icon.Width + _gap, NameWidth(finalSize.Width), finalSize.Height);
        var width = _count.DesiredSize.Width;
        Place(_count, finalSize.Width - width - _gap * 2, width, finalSize.Height);
        return finalSize;
    }

    /// <summary>Puts a control in the middle of a line.</summary>
    internal static void Place(Control control, double x, double width, double height)
    {
        var own = Math.Min(control.DesiredSize.Height, height);
        control.Arrange(new Rect(x, (height - own) / 2, Math.Max(0, width), own));
    }

    private double Start(double width) =>
        _gap + Math.Min(_level * _indent, Math.Max(0, width - After - _name));

    private double NameWidth(double width) => Math.Max(0, width - Start(width) - After + _gap);

    /// <summary>What the line needs besides indent and name.</summary>
    private double After => _sign + 2 + _icon.Width + (_gap * 5) + _count.DesiredSize.Width;
}
