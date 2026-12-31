using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>What the user does with a secret field.</summary>
public sealed class SecretFieldTests : IDisposable
{
    private readonly SecretFieldFixture _fixture = new();

    private SecretField Field => _fixture.Field;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public void Taking_the_text_clears_the_field()
    {
        _fixture.Type("mock-password");
        Assert.Equal(13, _fixture.Changes);

        using var secret = Field.Take();

        Assert.Equal("mock-password", secret.Span);
        Assert.True(Field.IsEmpty);
        Assert.Equal(14, _fixture.Changes);
        Assert.Equal(0, _fixture.Line.Count);
        _fixture.Buffers.CheckCleared();
    }

    [AvaloniaFact]
    public void Clear_and_leaving_the_window_clear_the_buffers()
    {
        _fixture.Type(new string('m', 200));
        Field.Clear();
        _fixture.Buffers.CheckCleared();

        Field.IsShown = true;
        _fixture.Type("mock");
        _fixture.Panel.Children.Remove(Field);
        Assert.True(Field.IsEmpty);
        Assert.False(Field.IsShown);
        _fixture.Buffers.CheckCleared();

        _fixture.Panel.Children.Insert(1, Field);
        Field.Focus();
        _fixture.Type("mock");
        _fixture.Window.Close();
        Assert.True(Field.IsEmpty);
        _fixture.Buffers.CheckCleared();
    }

    [AvaloniaFact]
    public void A_handler_that_fails_does_not_keep_the_text()
    {
        _fixture.Type("mock");
        Field.Changed += (_, _) => throw new InvalidOperationException("broken");

        Assert.Throws<InvalidOperationException>(() => Field.Take());

        Assert.True(Field.IsEmpty);
        _fixture.Buffers.CheckCleared();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_paste_that_ends_after_clear_is_dropped(bool detach)
    {
        var clipboard = new TaskCompletionSource<string?>();
        var paste = Field.PasteAsync(() => clipboard.Task);

        if (detach)
        {
            _fixture.Panel.Children.Remove(Field);
        }
        else
        {
            Field.Clear();
        }
        clipboard.SetResult("mock-password");
        await paste.Bounded();

        Assert.True(Field.IsEmpty);
        Assert.Equal(0, _fixture.Changes);
        Assert.Equal(0, _fixture.Buffers.Count);
        await Field.PasteAsync(() => Task.FromResult<string?>("later")).Bounded();
        Assert.Equal("later", _fixture.Taken());
    }

    [AvaloniaFact]
    public async Task A_paste_for_a_disabled_field_is_dropped()
    {
        var clipboard = new TaskCompletionSource<string?>();
        var paste = Field.PasteAsync(() => clipboard.Task);

        Field.IsEnabled = false;
        clipboard.SetResult("mock-password");
        await paste.Bounded();

        Assert.True(Field.IsEmpty);
    }

    [AvaloniaFact]
    public async Task Paste_replaces_the_selection_and_reports_what_it_refuses()
    {
        Field.LargestLength = 10;
        _fixture.Type("old");
        _fixture.Press(PhysicalKey.A, RawInputModifiers.Control);
        await _fixture.Window.Clipboard!.SetTextAsync("mock\r\n");
        _fixture.Press(PhysicalKey.V, RawInputModifiers.Control);
        await Wait.Until(() => _fixture.Line.Count == 4);

        await Field.PasteAsync(() => Task.FromResult<string?>("a\nb")).Bounded();
        await Field.PasteAsync(() => Task.FromResult<string?>("1234567")).Bounded();
        await Field
            .PasteAsync(() => Task.FromException<string?>(new InvalidOperationException()))
            .Bounded();
        await Field.PasteAsync(() => Task.FromResult<string?>(null)).Bounded();

        Assert.Equal(
            [SecretRefusal.SeveralLines, SecretRefusal.TooLong, SecretRefusal.ClipboardFailed],
            _fixture.Refusals
        );
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public async Task Copy_and_cut_leave_the_clipboard_and_the_text()
    {
        await _fixture.Window.Clipboard!.SetTextAsync("before");
        foreach (var shown in new[] { false, true })
        {
            Field.IsShown = shown;
            _fixture.Type("mock");
            _fixture.Press(PhysicalKey.A, RawInputModifiers.Control);
            _fixture.Press(PhysicalKey.C, RawInputModifiers.Control);
            _fixture.Press(PhysicalKey.Insert, RawInputModifiers.Control);
            _fixture.Press(PhysicalKey.X, RawInputModifiers.Control);
            _fixture.Press(PhysicalKey.Z, RawInputModifiers.Control);
            Assert.Equal("mock", _fixture.Taken());
        }

        Assert.Equal("before", await _fixture.Window.Clipboard!.TryGetTextAsync());
    }

    [AvaloniaFact]
    public void Keys_move_and_delete()
    {
        _fixture.Type("abcdef");
        _fixture.Press(PhysicalKey.ArrowLeft);
        _fixture.Press(PhysicalKey.Backspace);
        _fixture.Press(PhysicalKey.Home);
        _fixture.Press(PhysicalKey.Delete);
        _fixture.Type("1");
        _fixture.Press(PhysicalKey.End);
        _fixture.Type("2");
        Assert.Equal("1bcdf2", _fixture.Taken());

        _fixture.Type("abcdef");
        _fixture.Press(PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        _fixture.Press(PhysicalKey.ArrowLeft, RawInputModifiers.Shift);
        _fixture.Press(PhysicalKey.ArrowLeft);
        _fixture.Type("1");
        _fixture.Press(PhysicalKey.Home, RawInputModifiers.Shift);
        _fixture.Type("2");
        Assert.Equal("2ef", _fixture.Taken());
    }

    [AvaloniaTheory]
    [InlineData(false, "one twX", "")]
    [InlineData(true, "one two X", "one two ")]
    public void Word_keys_show_words_only_in_a_shown_text(bool shown, string moved, string deleted)
    {
        Field.IsShown = shown;
        _fixture.Type("one two three");
        _fixture.Press(PhysicalKey.ArrowLeft, RawInputModifiers.Control);
        _fixture.Type("X");
        var text = _fixture.Taken();
        Assert.Equal(shown ? $"{moved}three" : "Xone two three", text);
        Field.IsShown = shown;

        _fixture.Type("one two three");
        _fixture.Press(PhysicalKey.Backspace, RawInputModifiers.Control);
        Assert.Equal(deleted, _fixture.Taken());
    }

    [AvaloniaFact]
    public void Enter_escape_and_tab_reach_the_owner()
    {
        var keys = new List<Key>();
        _fixture.Panel.KeyDown += (_, e) => keys.Add(e.Key);
        _fixture.Type("mock");

        _fixture.Press(PhysicalKey.Enter);
        _fixture.Press(PhysicalKey.Escape);
        _fixture.Press(PhysicalKey.ArrowLeft);

        Assert.Equal([Key.Enter, Key.Escape], keys);
        Assert.True(Field.IsFocused);
        _fixture.Press(PhysicalKey.Tab);
        Assert.True(Switch.IsFocused);
        _fixture.Press(PhysicalKey.Tab);
        Assert.True(_fixture.Other.IsFocused);
        _fixture.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public void Tab_selects_the_text_and_text_for_the_switch_is_not_taken()
    {
        _fixture.Type("mock");
        _fixture.Press(PhysicalKey.Tab);
        _fixture.Type("x");
        _fixture.Press(PhysicalKey.Backspace);
        Assert.Equal(4, _fixture.Changes);
        _fixture.Press(PhysicalKey.Tab, RawInputModifiers.Shift);
        Assert.True(Field.IsFocused);

        _fixture.Type("new");

        Assert.Equal("new", _fixture.Taken());
    }

    [AvaloniaFact]
    public void The_access_key_of_a_label_gives_the_focus()
    {
        _fixture.Other.Focus();

        _fixture.Press(PhysicalKey.AltLeft);
        _fixture.Press(PhysicalKey.M, RawInputModifiers.Alt);

        Assert.True(Field.IsFocused);
    }

    [AvaloniaFact]
    public void The_switch_shows_the_text_by_mouse_and_key()
    {
        _fixture.Type("mock");
        Assert.NotNull(Switch.Theme);
        Assert.All([.. Icons.Select(icon => icon.Data)], data => Assert.NotNull(data));
        Click(Switch.TranslatePoint(new Point(5, 5), _fixture.Window)!.Value);

        Assert.True(Field.IsShown);
        Assert.True(Field.IsFocused);
        Assert.Equal([false, true], Icons.Select(icon => icon.IsVisible));

        _fixture.Press(PhysicalKey.Tab);
        _fixture.Press(PhysicalKey.Space);
        _fixture.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Assert.False(Field.IsShown);
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public void The_mouse_places_the_caret_and_selects()
    {
        _fixture.Type("abcdef");
        var mark = _fixture.Line.CaretBounds.X / 6;

        Click(_fixture.At(mark * 2.2));
        Assert.Equal(mark * 2, _fixture.Line.CaretBounds.X, 0.01);
        _fixture.Type("1");
        _fixture.Window.MouseDown(_fixture.At(mark * 0.1), MouseButton.Left);
        _fixture.Window.MouseMove(_fixture.At(mark * 1.9), RawInputModifiers.LeftMouseButton);
        Assert.Equal(mark * 2, _fixture.Line.CaretBounds.X, 0.01);
        _fixture.Window.MouseUp(_fixture.At(mark * 1.9), MouseButton.Left);
        _fixture.Window.MouseMove(_fixture.At(mark * 4), RawInputModifiers.None);
        _fixture.Type("2");
        Assert.Equal("21cdef", _fixture.Taken());

        _fixture.Type("one two");
        Click(_fixture.At(mark * 5));
        Click(_fixture.At(mark * 5));
        _fixture.Type("x");
        Assert.Equal("x", _fixture.Taken());
    }

    /// <summary>The next key would replace what the mouse went on to select.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_drag_ends_with_the_focus_and_when_another_control_takes_the_mouse(bool focus)
    {
        _fixture.Type("abc");
        IPointer? pointer = null;
        Field.AddHandler(
            InputElement.PointerPressedEvent,
            (_, e) => pointer = e.Pointer,
            handledEventsToo: true
        );
        _fixture.Window.MouseDown(_fixture.At(0), MouseButton.Left);
        if (focus)
        {
            _fixture.Other.Focus();
            Field.Focus();
        }
        else
        {
            pointer!.Capture(_fixture.Other);
            pointer.Capture(null);
        }

        _fixture.Window.MouseMove(_fixture.At(40), RawInputModifiers.LeftMouseButton);
        _fixture.Type("x");

        Assert.Equal("xabc", _fixture.Taken());
    }

    [AvaloniaFact]
    public void The_context_menu_pastes_and_keeps_the_selection()
    {
        _fixture.Type("abc");
        _fixture.Press(PhysicalKey.A, RawInputModifiers.Control);
        _fixture.Window.MouseDown(_fixture.At(2), MouseButton.Right);
        _fixture.Window.MouseUp(_fixture.At(2), MouseButton.Right);

        var menu = Assert.IsType<SecretMenu>(Field.ContextFlyout);
        Assert.True(menu.IsOpen);
        Assert.Equal("Paste", Assert.IsType<MenuItem>(Assert.Single(menu.Items)).Header);
        menu.Hide();
        Field.Focus();
        _fixture.Type("x");
        Assert.Equal("x", _fixture.Taken());
    }

    [AvaloniaFact]
    public void A_long_text_scrolls_with_the_caret_and_leaves_no_gap()
    {
        _fixture.Type(new string('m', 100));
        var line = _fixture.Line;
        Assert.True(line.Scroll > 0);
        Assert.Equal(line.Bounds.Width - 1, line.CaretBounds.X, 0.01);

        _fixture.Press(PhysicalKey.Home);
        Assert.Equal((0, 0), (line.Scroll, line.CaretBounds.X));
        _fixture.Press(PhysicalKey.End);
        for (var each = 0; each < 97; each++)
        {
            _fixture.Press(PhysicalKey.Backspace);
        }
        Assert.Equal(0, line.Scroll);
    }

    [AvaloniaFact]
    public void The_field_keeps_its_size()
    {
        var size = Field.Bounds.Size;
        Field.HorizontalAlignment = HorizontalAlignment.Left;
        _fixture.Window.UpdateLayout();
        var smallest = Field.Bounds.Size;

        _fixture.Type(new string('m', 100));
        _fixture.Line.InvalidateMeasure();
        _fixture.Window.UpdateLayout();

        Assert.Equal(smallest, Field.Bounds.Size);
        Assert.Equal(size.Height, smallest.Height);
    }

    [AvaloniaFact]
    public void Letters_without_shift_tell_caps_lock()
    {
        var told = 0;
        Field.CapsLockChanged += (_, _) => told++;

        Letter(PhysicalKey.A, "a");
        Letter(PhysicalKey.A, "A", RawInputModifiers.Shift);
        Letter(PhysicalKey.Digit1, "1");
        Assert.False(Field.IsCapsLockOn);
        Letter(PhysicalKey.A, "A");
        Assert.True(Field.IsCapsLockOn);
        Letter(PhysicalKey.A, "A", RawInputModifiers.Shift);
        Letter(PhysicalKey.Q, "Q", RawInputModifiers.Control | RawInputModifiers.Alt);
        Assert.True(Field.IsCapsLockOn);
        _fixture.Press(PhysicalKey.CapsLock);
        Assert.False(Field.IsCapsLockOn);
        Letter(PhysicalKey.A, "a", RawInputModifiers.Shift);
        Assert.True(Field.IsCapsLockOn);
        Letter(PhysicalKey.A, "a");

        Assert.False(Field.IsCapsLockOn);
        Assert.Equal(4, told);

        void Letter(PhysicalKey key, string text, RawInputModifiers held = RawInputModifiers.None)
        {
            _fixture.Press(key, held);
            _fixture.Type(text);
        }
    }

    [AvaloniaFact]
    public void The_input_method_learns_nothing()
    {
        Assert.Null(_fixture.Client);
        using var fixture = new SecretFieldFixture(new MacTraits());
        var client = fixture.Client!;
        fixture.Type("mock");

        Assert.Equal("", client.SurroundingText);
        Assert.False(client.SupportsSurroundingText);
        Assert.Equal(default, client.Selection);
        Assert.Equal(0, client.CursorRectangle.X);
        fixture.Field.IsShown = true;
        Assert.True(client.CursorRectangle.X > 0);
        var options = TextInputOptions.FromStyledElement(fixture.Field);
        Assert.Equal(
            (TextInputContentType.Password, true, false, false),
            (
                options.ContentType,
                options.IsSensitive,
                options.ShowSuggestions,
                options.AutoCapitalization
            )
        );
    }

    [AvaloniaFact]
    public void Keys_of_a_composed_text_are_left_to_the_input_method()
    {
        using var fixture = new SecretFieldFixture(new MacTraits());
        var client = fixture.Client!;
        var resets = 0;
        client.ResetRequested += (_, _) => resets++;
        fixture.Type("ab");

        client.SetPreeditText("\u00B4");
        fixture.Press(PhysicalKey.Backspace);
        client.SetPreeditText(null);
        fixture.Window.KeyTextInput("\u00E9");
        Assert.Equal("ab\u00E9", fixture.Taken());
        Assert.Equal(0, resets);

        client.SetPreeditText("\u00B4");
        fixture.Field.Clear();
        Assert.Equal(1, resets);
        fixture.Type("a");
        fixture.Press(PhysicalKey.Backspace);
        Assert.True(fixture.Field.IsEmpty);
    }

    [AvaloniaFact]
    public void The_caret_blinks_only_with_the_focus()
    {
        Assert.True(_fixture.Line.IsBlinking);
        _fixture.Other.Focus();
        Assert.False(_fixture.Line.IsBlinking);
        Field.Focus();
        _fixture.Panel.Children.Remove(Field);
        Assert.False(_fixture.Line.IsBlinking);
    }

    [AvaloniaFact]
    public void A_presenter_used_alone_stops_its_caret_when_it_leaves_the_window()
    {
        var line = new SecretPresenter();
        _fixture.Panel.Children.Add(line);
        line.Show(() => "mock", shown: true);
        line.Select(0, 4, 4, active: true);
        Assert.Equal((4, true), (line.Count, line.IsBlinking));

        _fixture.Panel.Children.Remove(line);

        Assert.False(line.IsBlinking);
    }

    private ToggleButton Switch => SecretFieldFixture.Part<ToggleButton>(Field);

    private PathIcon[] Icons =>
        [Field.FindControl<PathIcon>("ShowIcon")!, Field.FindControl<PathIcon>("HideIcon")!];

    private void Click(Point at)
    {
        _fixture.Window.MouseDown(at, MouseButton.Left);
        _fixture.Window.MouseUp(at, MouseButton.Left);
    }
}
