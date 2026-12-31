using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;
using QKeyhold.Ui.Secrets;

namespace QKeyhold.Ui.Tests.Secrets;

/// <summary>What the owner of a secret field is told, and what it may do.</summary>
public sealed class SecretOwnerTests : IDisposable
{
    private readonly SecretFieldFixture _fixture = new();
    private readonly List<bool> _ended = [];

    public SecretOwnerTests() => Field.PasteEnded += (_, e) => _ended.Add(e.Taken);

    private SecretField Field => _fixture.Field;

    public void Dispose() => _fixture.Dispose();

    [AvaloniaFact]
    public void A_loaded_text_comes_back_unchanged_and_untouched()
    {
        Field.LargestLength = 5;
        Field.IsShown = true;
        foreach (var stored in new[] { "mock-password\r\n", "a\nb\0\t\uD83D", "" })
        {
            Assert.True(Field.Load(stored));
            Assert.Equal((SecretState.Untouched, false), (Field.State, Field.IsShown));
            Assert.Equal(stored, _fixture.Taken());
        }
        Assert.Empty(_fixture.Refusals);
    }

    [AvaloniaFact]
    public void A_text_that_is_not_loaded_leaves_everything_as_it_was()
    {
        _fixture.Type("mock");
        Field.IsShown = true;

        Assert.False(Field.Load(new string('m', SecretEditor.LargestLoaded + 1)));

        Assert.Equal((SecretState.Edited, true, 4), (Field.State, Field.IsShown, _fixture.Changes));
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public async Task A_load_is_one_change_and_drops_a_paste()
    {
        _fixture.Type("old");
        var empty = new List<bool>();
        Field.Changed += (_, _) => empty.Add(Field.IsEmpty);
        var clipboard = new TaskCompletionSource<string?>();
        var paste = Field.PasteAsync(() => clipboard.Task);

        Assert.True(Field.Load("stored"));
        clipboard.SetResult("late");
        await paste.Bounded();

        Assert.Equal([false], empty);
        Assert.Equal([false], _ended);
        Assert.Equal("stored", _fixture.Taken());
    }

    [AvaloniaFact]
    public async Task The_state_tells_what_the_user_changed()
    {
        Assert.Equal(SecretState.Untouched, Field.State);
        Assert.True(Field.Load("stored"));
        _fixture.Press(PhysicalKey.Home);
        _fixture.Press(PhysicalKey.Backspace);
        await Field.PasteAsync(() => Task.FromResult<string?>("a\nb")).Bounded();
        Assert.Equal(SecretState.Untouched, Field.State);

        _fixture.Press(PhysicalKey.Delete);
        Assert.Equal(SecretState.Edited, Field.State);
        Field.Clear();
        Assert.Equal(SecretState.Untouched, Field.State);
        await Field.PasteAsync(() => Task.FromResult<string?>("mock")).Bounded();
        Assert.Equal(SecretState.Edited, Field.State);
        Field.Take().Dispose();
        Assert.Equal(SecretState.Untouched, Field.State);
    }

    /// <summary>One key by mistake must not make the rest of a lost text the new password.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_loss_stays_until_the_owner_acts(bool take)
    {
        Assert.True(Field.Load("mock-stored"));
        _fixture.Panel.Children.Remove(Field);
        _fixture.Panel.Children.Insert(0, Field);
        _fixture.Window.UpdateLayout();
        Field.Focus();

        _fixture.Type("x");
        Assert.Equal((SecretState.Lost, false), (Field.State, Field.IsEmpty));
        _fixture.Press(PhysicalKey.Backspace);
        Assert.Equal((SecretState.Lost, true), (Field.State, Field.IsEmpty));

        if (take)
        {
            Field.Take().Dispose();
        }
        else
        {
            Field.Clear();
        }
        Assert.Equal(SecretState.Untouched, Field.State);
        _fixture.Type("x");
        Assert.Equal(SecretState.Edited, Field.State);
    }

    [AvaloniaFact]
    public async Task Another_tab_loses_the_text_and_tells_the_owner()
    {
        var stored = new SecretField();
        var changes = 0;
        var tabs = new TabControl
        {
            ItemsSource = new[]
            {
                new TabItem { Header = "One", Content = stored },
                new TabItem { Header = "Two", Content = new TextBlock() },
            },
        };
        _fixture.Panel.Children.Add(tabs);
        _fixture.Window.UpdateLayout();
        Assert.True(stored.Load("mock-stored"));
        stored.IsShown = true;
        stored.Changed += (_, _) => changes++;

        Switch(1);
        Assert.Equal(
            (SecretState.Lost, true, false),
            (stored.State, stored.IsEmpty, stored.IsShown)
        );
        await Wait.Until(() => changes == 1);
        Switch(0);
        Assert.Equal(SecretState.Lost, stored.State);
        Assert.True(stored.Load("mock-stored"));
        Assert.Equal(SecretState.Untouched, stored.State);

        // A text the user deleted is not lost.
        stored.Focus();
        stored.SelectAll();
        _fixture.Press(PhysicalKey.Delete);
        Switch(1);
        Assert.Equal(SecretState.Edited, stored.State);

        void Switch(int tab)
        {
            tabs.SelectedIndex = tab;
            _fixture.Window.UpdateLayout();
            Assert.Equal(tab == 0, stored.IsAttachedToVisualTree());
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Clear_and_take_hide_the_text_again(bool take)
    {
        Field.IsShown = true;
        _fixture.Type("mock");
        if (take)
        {
            Field.Take().Dispose();
        }
        else
        {
            Field.Clear();
        }
        Assert.False(Field.IsShown);
    }

    [AvaloniaFact]
    public async Task A_handler_that_fails_while_the_window_empties_keeps_no_other_text()
    {
        using var failures = new LateFailures();
        Assert.True(_fixture.Other.Load("mock-other"));
        Field.IsShown = true;
        _fixture.Type("mock-first");
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        Field.Changed += broken;

        _fixture.Window.Content = null;

        Assert.All([Field, _fixture.Other], field => Assert.True(field.IsEmpty));
        Assert.False(_fixture.Other.IsAttachedToVisualTree());
        Assert.False(Field.IsShown);
        _fixture.Buffers.CheckCleared();
        await Wait.Until(() => failures.Count == 1);
        Field.Changed -= broken;
    }

    /// <summary>An owner whose Enter waits for a paste would wait forever.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_paste_ends_also_when_the_handler_of_the_change_fails(bool load)
    {
        _fixture.Type("mock");
        var clipboard = new TaskCompletionSource<string?>();
        var paste = Field.PasteAsync(() => clipboard.Task);
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        Field.Changed += broken;

        Assert.Throws<InvalidOperationException>(() =>
        {
            if (load)
            {
                Assert.True(Field.Load("stored"));
            }
            Field.Clear();
        });

        Field.Changed -= broken;
        Assert.Equal([false], _ended);
        Assert.Equal((SecretState.Untouched, !load), (Field.State, Field.IsEmpty));
        clipboard.SetResult("late");
        await paste.Bounded();
        Assert.Equal([false], _ended);
    }

    /// <summary>The paste takes the waiting half out, which changes the text.</summary>
    [AvaloniaFact]
    public async Task A_paste_that_is_too_long_after_a_half_does_not_count_as_taken()
    {
        Field.LargestLength = 6;
        _fixture.Type("mock\uD83D");
        Assert.False(Field.Enter("too long"));
        _fixture.Type("\uD83D");

        await Field.PasteAsync(() => Task.FromResult<string?>("too long")).Bounded();

        Assert.Equal([false], _ended);
        Assert.Equal([SecretRefusal.TooLong, SecretRefusal.TooLong], _fixture.Refusals);
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public async Task A_paste_of_line_ends_only_does_not_count_as_taken()
    {
        await Field.PasteAsync(() => Task.FromResult<string?>("\r\n")).Bounded();

        Assert.Equal([false], _ended);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_paste_the_owner_removes_at_once_does_not_count_as_taken(bool load)
    {
        var acted = false;
        Field.Changed += (_, _) =>
        {
            if (acted)
            {
                return;
            }
            acted = true;
            if (load)
            {
                Assert.True(Field.Load("stored"));
            }
            else
            {
                Field.Clear();
            }
        };

        await Field.PasteAsync(() => Task.FromResult<string?>("mock")).Bounded();

        Assert.Equal([false], _ended);
        Assert.Equal(load ? "stored" : "", _fixture.Taken());
    }

    /// <summary>The marks of a text that is gone made the next draw fail.</summary>
    [AvaloniaFact]
    public void A_deletion_is_complete_also_when_the_handler_of_the_edit_fails()
    {
        Assert.True(Field.Load("mock"));
        Field.IsShown = true;
        Field.SelectAll();
        var changes = _fixture.Changes;
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        Field.UserEdited += broken;

        Assert.Throws<InvalidOperationException>(() => _fixture.Press(PhysicalKey.Delete));

        Field.UserEdited -= broken;
        Assert.Equal(
            (SecretState.Edited, changes + 1, 0),
            (Field.State, _fixture.Changes, _fixture.Line.Count)
        );
        using var frame = _fixture.Window.CaptureRenderedFrame();
        _fixture.Type("x");
        Assert.Equal("x", _fixture.Taken());
    }

    /// <summary>A paste is the only way for an emoji where the input method is off.</summary>
    [AvaloniaTheory]
    [InlineData("\U0001F511")]
    [InlineData("\u2764\uFE0F")]
    [InlineData("\U0001F469\U0001F3FD\u200D\U0001F680")]
    public async Task An_emoji_is_pasted_whole_and_is_one_character(string emoji)
    {
        await _fixture.Window.Clipboard!.SetTextAsync("mock" + emoji);

        _fixture.Press(PhysicalKey.V, RawInputModifiers.Control);
        await Wait.Until(() => !Field.IsEmpty);

        Assert.Equal((5, false), (_fixture.Line.Count, Field.HasInvisible));
        Assert.Empty(_fixture.Refusals);
        Assert.True(_fixture.Other.Load("mock" + emoji));
        Assert.True(Field.HasSameText(_fixture.Other));
        _fixture.Press(PhysicalKey.Backspace);
        Assert.Equal("mock", _fixture.Taken());
    }

    /// <summary>Windows sends an emoji in two halves, and the owner can act between them.</summary>
    [AvaloniaFact]
    public void A_half_that_waits_is_not_part_of_the_text()
    {
        Assert.True(_fixture.Other.Load("mock"));
        _fixture.Type("mock");
        _fixture.Press(PhysicalKey.ArrowLeft);
        _fixture.Type("\uD83D");
        var read = new List<string>();

        Field.Read(read, (text, all) => all.Add(text.ToString()));
        Assert.Equal(["mock"], read);
        Assert.True(Field.HasSameText(_fixture.Other));
        Assert.True(_fixture.Other.HasSameText(Field));
        _fixture.Type("\uDD11");
        Assert.Equal("moc\uD83D\uDD11k", _fixture.Taken());

        _fixture.Type("\uD83D");
        Assert.True(Field.IsEmpty);
        Assert.Equal("", _fixture.Taken());
        _fixture.Buffers.CheckNotHolding("mock", except: 1);
    }

    [AvaloniaFact]
    public async Task Take_during_a_paste_fails_and_the_end_is_told()
    {
        var clipboard = new TaskCompletionSource<string?>();
        var other = new TaskCompletionSource<string?>();
        var paste = Field.PasteAsync(() => clipboard.Task);
        var second = Field.PasteAsync(() => other.Task);
        Assert.True(Field.IsPasting);
        Assert.Throws<InvalidOperationException>(() => Field.Take());

        clipboard.SetResult("mock");
        await paste.Bounded();
        Assert.True(Field.IsPasting);
        other.SetResult(null);
        await second.Bounded();

        Assert.False(Field.IsPasting);
        Assert.Equal([true, false], _ended);
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public async Task A_paste_that_takes_too_long_is_refused()
    {
        Field.PasteBound = TimeSpan.Zero;
        var clipboard = new TaskCompletionSource<string?>();

        await Field.PasteAsync(() => clipboard.Task).Bounded();
        clipboard.SetResult("late");

        Assert.Equal([SecretRefusal.ClipboardFailed], _fixture.Refusals);
        Assert.Equal([false], _ended);
        Assert.True(Field.IsEmpty);
    }

    [AvaloniaFact]
    public async Task A_dropped_paste_ends_at_once_and_once()
    {
        var clipboard = new TaskCompletionSource<string?>();
        var paste = Field.PasteAsync(() => clipboard.Task);

        Field.Clear();
        Assert.Equal([false], _ended);
        clipboard.SetResult("late");
        await paste.Bounded();

        Assert.Equal([false], _ended);
    }

    [AvaloniaFact]
    public async Task A_paste_whose_handler_fails_reaches_the_application()
    {
        using var failures = new LateFailures();
        EventHandler broken = (_, _) => throw new InvalidOperationException("broken");
        Field.Changed += broken;

        await Field.PasteAsync(() => Task.FromResult<string?>("mock")).Bounded();

        Field.Changed -= broken;
        Assert.Equal([false], _ended);
        await Wait.Until(() => failures.Count == 1);
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public async Task Another_thread_is_refused_before_anything_changes()
    {
        _fixture.Type("mock");
        var changes = _fixture.Changes;

        Action[] calls =
        [
            Field.Clear,
            () => Field.Take().Dispose(),
            () => Assert.True(Field.Load("x")),
            () => Field.HasSameText(_fixture.Other),
            () => Field.Read(0, (_, _) => { }),
            () => Field.Enter("x"),
            Field.SelectAll,
            () => _ = Field.HasInvisible,
            () => _ = Field.IsEmpty,
            () => Field.LargestLength = 1,
            () => Field.Texts = null,
            () => _ = Field.PasteAsync(),
            () => _ = Field.PasteAsync(() => Task.FromResult<string?>("x")),
        ];
        foreach (var call in calls)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Task.Run(call)).Bounded();
        }

        Assert.Equal((changes, 4), (_fixture.Changes, _fixture.Line.Count));
        Assert.NotNull(Field.Texts);
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public void Two_fields_are_compared_and_read_without_a_copy()
    {
        _fixture.Type("mock");
        Assert.False(Field.HasSameText(_fixture.Other));
        Assert.True(_fixture.Other.Load("mocK"));
        Assert.False(Field.HasSameText(_fixture.Other));
        Assert.True(_fixture.Other.Load("mock"));
        Assert.True(Field.HasSameText(_fixture.Other));

        var lengths = new List<int>();
        Field.Read(lengths, (text, found) => found.Add(text.Length));

        Assert.Equal([4], lengths);
        Assert.Equal(5 - 1, _fixture.Changes);
        Assert.Equal("mock", _fixture.Taken());
    }

    [AvaloniaFact]
    public async Task Characters_the_user_cannot_see_are_taken_and_told()
    {
        await Field.PasteAsync(() => Task.FromResult<string?>("mock\u200Bpass")).Bounded();

        Assert.True(Field.HasInvisible);
        Assert.Equal([true], _ended);
        Assert.Equal("mock\u200Bpass", _fixture.Taken());
        Assert.False(Field.HasInvisible);
    }

    /// <summary>The cost is in the output. The bound is for a quiet host, so it is not checked.</summary>
    [AvaloniaTheory]
    [InlineData("a font", 'a', 26)]
    [InlineData("no font", '\uE000', 4000)]
    public void A_key_in_a_long_shown_text_is_measured(string name, char first, int count)
    {
        var text = new char[4095];
        for (var index = 0; index < text.Length; index++)
        {
            text[index] = (char)(first + (index % count));
        }
        Assert.True(Field.Load(text));
        var watch = Stopwatch.StartNew();
        Field.IsShown = true;
        var shown = watch.Elapsed;
        watch.Restart();
        _fixture.Type("x");
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"{name}: show {shown.TotalMilliseconds:F1} ms, a key {watch.Elapsed.TotalMilliseconds:F1} ms"
        );
        Assert.Equal(4096, _fixture.Line.Count);
    }
}
