using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.View;
using QKeyhold.Ui.Tests.Databases;

namespace QKeyhold.Ui.Tests;

/// <summary>Input in every window of the program counts, and after a long sleep the first one does nothing.</summary>
public sealed class InputWatchTests
{
    [AvaloniaFact]
    public async Task Keys_mouse_and_dialogs_count_as_use()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Window;
        var count = 0;
        window.InputComes += _ => count++;
        // Where the pointer was before is not known, so the first place is no move.
        window.MouseMove(new Point(20, 300));
        Assert.Equal(0, count);

        Check(() => window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.None));
        Check(() => window.MouseMove(new Point(30, 300)));
        Check(() => window.MouseDown(new Point(30, 300), MouseButton.Right));
        Check(() => window.MouseWheel(new Point(30, 300), new Vector(0, 1)));
        window.ShowText("title", "text", atEnd: false);
        var text = Assert.IsType<TextWindow>(Assert.Single(window.OwnedWindows));
        Check(() => text.MouseMove(new Point(10, 10)));
        text.Close();
        fixture.Choose(CommandId.About);
        await Wait.Until(() => window.OwnedWindows.Count == 1);
        var about = window.OwnedWindows[0];
        Check(() => about.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None));
        about.Close();
        // A window without the main window above it is none of ours to count.
        var other = new Window();
        other.Show();
        var before = count;
        other.MouseMove(new Point(10, 10));
        Assert.Equal(before, count);
        other.Close();

        void Check(Action use)
        {
            var at = count;
            use();
            Assert.True(count > at);
        }
    }

    /// <summary>
    /// The systems tell of the pointer again when a window opens, closes or moves under it. Nobody uses the
    /// program then.
    /// </summary>
    [AvaloniaFact]
    public void A_pointer_that_stays_on_its_place_of_the_screen_is_no_use()
    {
        using var fixture = new WindowFixture();
        var window = fixture.Window;
        var count = 0;
        window.InputComes += _ => count++;
        window.MouseMove(new Point(300, 300));

        window.MouseMove(new Point(300, 300));
        window.Position = new PixelPoint(100, 50);
        window.MouseMove(new Point(200, 250));
        window.ShowText("title", "text", atEnd: false);
        var text = window.OwnedWindows[0];
        text.Position = new PixelPoint(200, 200);
        text.MouseMove(new Point(100, 100));
        text.Close();

        Assert.Equal(0, count);
        window.MouseMove(new Point(201, 250));
        Assert.Equal(1, count);
        // A button and the wheel need no move.
        window.MouseWheel(new Point(201, 250), new Vector(0, 1));
        window.MouseDown(new Point(201, 250), MouseButton.Right);
        Assert.Equal(3, count);
    }

    [AvaloniaFact]
    public async Task The_time_goes_on_while_the_pointer_stays()
    {
        var clock = new SleepClock();
        using var fixture = new DatabaseFixture(clock);
        await fixture.Open(MockContent.Personal());
        fixture.Window.MouseMove(new Point(300, 300));
        fixture.Window.MouseMove(new Point(301, 300));

        clock.Slept += TimeSpan.FromMinutes(6);
        fixture.Window.MouseMove(new Point(301, 300));
        clock.Slept += TimeSpan.FromMinutes(6);

        await fixture.Until(TabState.Locked);
    }

    /// <summary>The menu bar of macOS gives no event for the click before the command.</summary>
    [AvaloniaFact]
    public async Task After_the_time_a_menu_command_locks_and_does_nothing()
    {
        var clock = new SleepClock();
        using var fixture = new DatabaseFixture(clock);
        await fixture.Open(MockContent.Personal());
        fixture.Press(PhysicalKey.ArrowDown);
        await Wait.Until(() => fixture.Main.Item(CommandId.CopyPassword).IsEnabled);
        clock.Slept = TimeSpan.FromMinutes(10);

        fixture.Run(CommandId.CopyPassword);

        Assert.Equal(TabState.Locked, fixture.Tab.Header.State);
        await fixture.Cleared();
        fixture.Layout();
        Assert.Equal(0, fixture.Clipboard.Puts);
    }

    /// <summary>The key was meant for the table. Its letter must not be the start of a password.</summary>
    [AvaloniaTheory]
    [InlineData("letter")]
    [InlineData("shortcut")]
    [InlineData("mouse")]
    public async Task After_the_time_the_first_input_locks_and_reaches_nothing(string input)
    {
        var clock = new SleepClock();
        using var fixture = new DatabaseFixture(clock);
        await fixture.Open(MockContent.Personal());
        var tab = fixture.Tab;
        clock.Slept = TimeSpan.FromMinutes(10);

        switch (input)
        {
            case "letter":
                fixture.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.None);
                fixture.Window.KeyTextInput("a");
                fixture.Window.KeyReleaseQwerty(PhysicalKey.A, RawInputModifiers.None);
                break;
            case "shortcut":
                // It would close the tab.
                fixture.Press(PhysicalKey.W, RawInputModifiers.Control);
                break;
            default:
                // So would this button.
                var close = fixture
                    .View.Heads.Single()
                    .GetVisualDescendants()
                    .OfType<Button>()
                    .Single();
                fixture.Layout();
                var place = close.TranslatePoint(
                    close.Bounds.Center - close.Bounds.Position,
                    fixture.Window
                );
                fixture.Window.MouseDown(place!.Value, MouseButton.Left);
                fixture.Window.MouseUp(place.Value, MouseButton.Left);
                break;
        }

        Assert.Same(tab, fixture.View.Selected);
        Assert.Equal(TabState.Locked, tab.Header.State);
        Assert.Empty(fixture.Entries.Lines);
        using (var typed = tab.Form.Take())
        {
            Assert.Equal(0, typed.Span.Length);
        }
        await fixture.Cleared();
        await fixture.Unlock();
    }

    private sealed class SleepClock : TimeProvider
    {
        internal TimeSpan Slept { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Slept;
    }
}
