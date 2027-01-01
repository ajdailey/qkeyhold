using System.Collections.Concurrent;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.View;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;
using QKeyhold.Kdbx.Tests.Support;
using QKeyhold.Ui.Databases;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>
/// The main window with the real engine, mock files, and the mouse and keyboard of a user. At the end every
/// buffer with a secret has to be cleared.
/// </summary>
internal sealed class DatabaseFixture : IDisposable
{
    private readonly TemporaryFolder _files = new();
    private readonly ConcurrentBag<char[]> _texts = [];
    private readonly WindowFixture _window;

    /// <param name="clock">Tells the time; the system by default.</param>
    /// <param name="os">The platform it behaves as; Linux by default.</param>
    internal DatabaseFixture(TimeProvider? clock = null, OsTraits? os = null)
    {
        SecretText.Made.Value = _texts.Add;
        SecretCharacters.Made.Value = _texts.Add;
        _window = new WindowFixture(os, clock);
        Window.FileChooser.Storage = () => Storage;
    }

    internal WindowFixture Main => _window;

    internal MainWindow Window => _window.Window;

    internal FakeSystemClipboard Clipboard => _window.Clipboard;

    internal FakeStorage Storage { get; } = new();

    internal DatabasesView View => (DatabasesView)Window.Databases;

    internal DatabaseTab Tab => View.Selected!;

    internal EntryList Entries => Tab.Panes.Entries.List;

    internal GroupTree Groups => Tab.Panes.Groups;

    /// <summary>The control with the keyboard focus.</summary>
    internal IInputElement? Focused => Window.FocusManager.GetFocusedElement();

    public void Dispose()
    {
        _window.Dispose();
        _files.Dispose();
        Assert.True(_window.Engine.IsCleared, "A database or a key is not cleared");
        Assert.All(_texts, text => Assert.DoesNotContain(text, each => each != 0));
    }

    internal string Write(string name, byte[] content)
    {
        var path = _files.File(name);
        File.WriteAllBytes(path, content);
        return path;
    }

    /// <summary>Chooses a file with the shortcut and waits for the form.</summary>
    /// <param name="path">The file.</param>
    /// <param name="held">The modifier of the platform.</param>
    internal async Task Choose(string path, RawInputModifiers held = RawInputModifiers.Control)
    {
        Storage.Answer = new Uri(path);
        var before = View.Selected;
        Press(PhysicalKey.O, held);
        await Wait.Until(
            () => Task.FromResult(View.Selected is not null && View.Selected != before),
            () =>
                $"the form of a file. Asked {Storage.Asked.Count} times, {string.Join('\n', Main.Log)}"
        );
        Layout();
    }

    /// <summary>Opens a file with its right password.</summary>
    internal async Task Open(byte[] content, string name = "mock.kdbx")
    {
        await Choose(Write(name, content));
        await Unlock();
    }

    internal async Task Unlock(string password = Fixture.Password)
    {
        Type(password);
        Press(PhysicalKey.Enter);
        await Until(TabState.Open);
    }

    internal async Task Until(TabState state)
    {
        await Wait.Until(() => Tab.Header.State == state);
        Layout();
    }

    /// <summary>Waits until the session behind a lock has cleared everything.</summary>
    internal Task Cleared() => Wait.Until(() => _window.Engine.IsCleared);

    internal void Type(string text)
    {
        foreach (var letter in text)
        {
            Window.KeyTextInput(letter.ToString());
        }
    }

    internal void Press(PhysicalKey key, RawInputModifiers held = RawInputModifiers.None)
    {
        Window.KeyPressQwerty(key, held);
        Window.KeyReleaseQwerty(key, held);
        Layout();
    }

    internal void Click(Visual target, double x = 10, double y = 10, int count = 1)
    {
        Layout();
        var place = target.TranslatePoint(new Point(x, y), Window)!.Value;
        Window.MouseMove(place);
        for (var i = 0; i < count; i++)
        {
            Window.MouseDown(place, MouseButton.Left);
            Window.MouseUp(place, MouseButton.Left);
        }
        Layout();
    }

    internal void Run(CommandId command) => _window.Choose(command);

    /// <summary>Changes the size. The window learns of it from its platform.</summary>
    internal void Resize(double width, double height)
    {
        (Window.Width, Window.Height) = (width, height);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Layout();
        Assert.Equal(new Size(width, height), Window.Bounds.Size);
    }

    /// <summary>Draws, as a screen would. Each tick also runs what waits for the next layout.</summary>
    internal void Layout()
    {
        Draw();
        // A text that found no time is laid out in a later turn.
        for (var i = 0; TextTurn.IsAwaited && i < 1000; i++)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Draw();
        }

        void Draw()
        {
            Window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        }
    }

    /// <summary>The lines of the table as a screen reader reads them.</summary>
    internal string[] Spoken(RowPanel panel)
    {
        Layout();
        return [.. panel.Lines.OrderBy(line => line.Index).Select(line => line.Spoken)];
    }

    internal string[] Titles() => [.. Spoken(Entries).Select(line => line.Split(',')[0])];

    /// <summary>Every text in the window and its open tooltips.</summary>
    internal string AllText()
    {
        Layout();
        return string.Join(
            '\n',
            Window.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text)
        );
    }

    /// <summary>
    /// Waits until the details show a text. The table, or the form to unlock, can have the same text before.
    /// </summary>
    internal Task Details(string text) =>
        Wait.Until(() =>
        {
            Layout();
            return Tab
                .Panes.Details.GetVisualDescendants()
                .OfType<TextBlock>()
                .Any(block =>
                    block.IsEffectivelyVisible
                    && block.Text?.Contains(text, StringComparison.Ordinal) == true
                );
        });

    /// <summary>
    /// Times some calls with the layout after each, and the picture on its own: the program draws it on
    /// another thread.
    /// </summary>
    internal string Times(int times, Action<int> action)
    {
        var (work, pictures) = (new List<double>(), new List<double>());
        for (var i = 0; i < times; i++)
        {
            var start = Stopwatch.GetTimestamp();
            action(i);
            Window.UpdateLayout();
            var middle = Stopwatch.GetTimestamp();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            work.Add(Stopwatch.GetElapsedTime(start, middle).TotalMilliseconds);
            pictures.Add(Stopwatch.GetElapsedTime(middle).TotalMilliseconds);
        }
        work.Sort();
        pictures.Sort();
        return $"{work[work.Count / 2]:F1} ms, at most {work[^1]:F1} ms; "
            + $"picture {pictures[pictures.Count / 2]:F1} ms, at most {pictures[^1]:F1} ms";
    }
}
