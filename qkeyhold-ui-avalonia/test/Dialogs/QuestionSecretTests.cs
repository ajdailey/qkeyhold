using System.Security.Cryptography;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Security;
using QKeyhold.Ui.Dialogs;
using QKeyhold.Ui.Secrets;
using QKeyhold.Ui.Tests.Secrets;

namespace QKeyhold.Ui.Tests.Dialogs;

/// <summary>What the panel does as the owner of two fields: pastes, losses, failures and memory.</summary>
public sealed class QuestionSecretTests : IDisposable
{
    private const byte Mask = 0x5A;

    private readonly SecretBuffers _buffers = new();
    private readonly List<IReadOnlyList<SecretText>?> _answers = [];
    private readonly QuestionPanel _panel;
    private readonly Window _window;
    private Action _answered = () => { };

    public QuestionSecretTests()
    {
        var form = new QuestionForm("Mock", UiText.ButtonOk, UiText.ButtonCancel)
        {
            Fields = ["_Password:", "_Repeat:"],
        };
        _panel = new QuestionPanel(form, answers =>
        {
            _answers.Add(answers);
            _answered();
        });
        _window = new Window
        {
            Width = 500,
            Height = 400,
            Content = _panel,
        };
        _window.Show();
        _window.UpdateLayout();
        First.Focus();
    }

    private SecretField First => _panel.Fields[0].Box;

    private SecretField Second => _panel.Fields[1].Box;

    public void Dispose()
    {
        foreach (var secret in _answers.OfType<IReadOnlyList<SecretText>>().SelectMany(all => all))
        {
            secret.Dispose();
        }
        _window.Close();
        _buffers.Dispose();
    }

    [AvaloniaFact]
    public async Task A_notice_tells_what_was_refused_until_the_text_changes()
    {
        await First.PasteAsync(() => Task.FromResult<string?>("a\nb")).Bounded();
        Assert.Equal(Messages.Get(UiText.SecretSeveralLines), Notice);
        Type("a");
        Assert.Null(Notice);
        await First.PasteAsync(() => Task.FromResult<string?>("a\tb")).Bounded();
        Assert.Equal(Messages.Get(UiText.SecretControlCharacter), Notice);

        await First
            .PasteAsync(() => Task.FromException<string?>(new InvalidOperationException()))
            .Bounded();
        Assert.Equal(Messages.Get(UiText.SecretClipboardFailed), Notice);
        _window.KeyTextInput(new string('m', First.LargestLength));
        Assert.Equal(Messages.Format(UiText.SecretTooLong, First.LargestLength), Notice);

        Press(PhysicalKey.A);
        Type("A");
        Assert.Equal(Messages.Get(UiText.SecretCapsLock), Notice);
    }

    [AvaloniaFact]
    public async Task Characters_the_user_cannot_see_are_named_while_they_are_there()
    {
        await First.PasteAsync(() => Task.FromResult<string?>("mock\u200B")).Bounded();
        Assert.Equal(Messages.Get(UiText.SecretInvisible), Notice);

        Press(PhysicalKey.Backspace);
        Press(PhysicalKey.Backspace);
        Assert.Null(Notice);
    }

    [AvaloniaFact]
    public async Task Enter_waits_for_every_paste()
    {
        var (one, two) = (new TaskCompletionSource<string?>(), new TaskCompletionSource<string?>());
        var pastes = Task.WhenAll(
            First.PasteAsync(() => one.Task),
            Second.PasteAsync(() => two.Task)
        );

        Press(PhysicalKey.Enter);
        Press(PhysicalKey.Enter);
        Assert.Empty(_answers);
        one.SetResult("mock1");
        await Wait.Until(() => !First.IsEmpty);
        Assert.Empty(_answers);
        two.SetResult("mock2");
        await pastes.Bounded();

        Assert.Equal(["mock1", "mock2"], Answer());
    }

    /// <summary>The paste would send what the user typed so far.</summary>
    [AvaloniaTheory]
    [InlineData("same")]
    [InlineData("other")]
    [InlineData("delete")]
    [InlineData("paste")]
    public async Task An_edit_after_enter_ends_the_wait_for_a_paste(string edit)
    {
        Assert.True(Second.Load("mock"));
        var clipboard = new TaskCompletionSource<string?>();
        var paste = First.PasteAsync(() => clipboard.Task);
        Press(PhysicalKey.Enter);

        switch (edit)
        {
            case "same":
                Type("h");
                break;
            case "other":
                Second.Focus();
                Type("h");
                break;
            case "delete":
                Second.Focus();
                Press(PhysicalKey.Backspace);
                break;
            default:
                await Second.PasteAsync(() => Task.FromResult<string?>("h")).Bounded();
                break;
        }
        clipboard.SetResult("mock");
        await paste.Bounded();

        Assert.Empty(_answers);
        First.Focus();
        Press(PhysicalKey.Enter);
        Assert.Single(_answers);
    }

    [AvaloniaTheory]
    [InlineData("a\nb")]
    [InlineData(null)]
    public async Task Enter_sends_nothing_after_a_paste_that_brought_nothing(string? text)
    {
        var clipboard = new TaskCompletionSource<string?>();
        var paste = First.PasteAsync(() => clipboard.Task);

        Press(PhysicalKey.Enter);
        clipboard.SetResult(text);
        await paste.Bounded();

        Assert.Empty(_answers);
        await First.PasteAsync(() => Task.FromResult<string?>("later")).Bounded();
        Assert.Empty(_answers);
        Press(PhysicalKey.Enter);
        Assert.Equal(["later", ""], Answer());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Clear_and_escape_end_the_wait_for_a_paste(bool escape)
    {
        var clipboard = new TaskCompletionSource<string?>();
        var paste = First.PasteAsync(() => clipboard.Task);
        Press(PhysicalKey.Enter);

        if (escape)
        {
            Press(PhysicalKey.Escape);
            Assert.Null(Assert.Single(_answers));
        }
        else
        {
            _panel.Clear();
        }
        clipboard.SetResult("mock");
        await paste.Bounded();
        // It would be sent with the Enter from before.
        await First.PasteAsync(() => Task.FromResult<string?>("later")).Bounded();

        Assert.Equal(escape ? 1 : 0, _answers.Count);
    }

    [AvaloniaFact]
    public void Clear_empties_every_field_and_passes_on_the_first_failure()
    {
        Assert.True(First.Load("mock"));
        Assert.True(Second.Load("mock"));
        First.Changed += (_, _) => throw new InvalidOperationException("first");
        Second.Changed += (_, _) => throw new InvalidOperationException("second");

        var failure = Assert.Throws<InvalidOperationException>(_panel.Clear);

        Assert.Equal("first", failure.Message);
        Assert.Equal((true, true), (First.IsEmpty, Second.IsEmpty));
        _buffers.CheckCleared();
    }

    [AvaloniaFact]
    public void Escape_answers_and_empties_every_field_also_when_a_handler_fails()
    {
        Assert.True(First.Load("mock"));
        Assert.True(Second.Load("mock"));
        First.Changed += (_, _) => throw new InvalidOperationException("broken");

        Assert.Throws<InvalidOperationException>(() => Press(PhysicalKey.Escape));

        Assert.Null(Assert.Single(_answers));
        _buffers.CheckCleared();
    }

    /// <summary>The first answer is lost, so the next Enter would send an incomplete one.</summary>
    [AvaloniaFact]
    public void An_answer_that_fails_at_the_first_field_empties_the_second()
    {
        Assert.True(First.Load("mock"));
        Assert.True(Second.Load("mock"));
        First.Changed += (_, _) => throw new InvalidOperationException("broken");

        Assert.Throws<InvalidOperationException>(() => Press(PhysicalKey.Enter));

        Assert.Empty(_answers);
        _buffers.CheckCleared();
    }

    [AvaloniaFact]
    public void Answers_whose_receiver_fails_are_cleared()
    {
        Type("mock");
        _answered = () => throw new InvalidOperationException("broken");

        Assert.Throws<InvalidOperationException>(() => Press(PhysicalKey.Enter));

        Assert.All(Assert.Single(_answers)!, answer =>
            Assert.Throws<ObjectDisposedException>(() => answer.Span.Length)
        );
        _buffers.CheckCleared();
    }

    /// <summary>An empty password would go out for one that the user had typed.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lost_text_is_no_empty_answer(bool later)
    {
        Type("mock");
        var changed = new TaskCompletionSource();
        First.Changed += (_, _) => changed.TrySetResult();
        _window.Content = null;
        if (later)
        {
            await changed.Task.Bounded();
        }
        _window.Content = _panel;
        _window.UpdateLayout();
        await changed.Task.Bounded();
        Assert.Equal(Messages.Get(UiText.SecretLost), Notice);

        Second.Focus();
        Press(PhysicalKey.Enter);
        Assert.Empty(_answers);
        Assert.True(First.IsFocused);
        await First.PasteAsync(() => Task.FromResult<string?>("a\nb")).Bounded();
        Press(PhysicalKey.Enter);
        Assert.Empty(_answers);

        Type("again");
        Assert.Null(Notice);
        Press(PhysicalKey.Enter);
        Assert.Equal(["again", ""], Answer());
    }

    /// <summary>
    /// The secret of the first field is nowhere in the memory of the process afterwards. "part" fails at
    /// the second field, when the first answer is taken already.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("accept")]
    [InlineData("decline")]
    [InlineData("part")]
    [InlineData("receiver")]
    public void No_copy_stays_in_memory(string end)
    {
        Assert.SkipUnless(File.Exists("/proc/self/mem"), "Reads the memory as only Linux allows");
        const int length = 24;
        var masked = new byte[length];
        for (var index = 0; index < length; index++)
        {
            masked[index] = (byte)(RandomNumberGenerator.GetInt32('a', 'z' + 1) ^ Mask);
            _window.KeyTextInput(((char)(masked[index] ^ Mask)).ToString());
        }
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        // The one in the field, which also shows that the search finds it.
        Assert.Equal([1, 0], Count());
        Assert.True(Second.Load("mock"));
        if (end == "part")
        {
            Second.Changed += (_, _) => throw new InvalidOperationException("broken");
        }
        else if (end == "receiver")
        {
            _answered = () => throw new InvalidOperationException("broken");
        }

        if (end is "part" or "receiver")
        {
            Assert.Throws<InvalidOperationException>(() => Press(PhysicalKey.Enter));
        }
        else
        {
            Press(end == "accept" ? PhysicalKey.Enter : PhysicalKey.Escape);
        }
        if (end == "accept")
        {
            Assert.Equal([1, 0], Count());
            foreach (var answer in Assert.Single(_answers)!)
            {
                answer.Dispose();
            }
        }

        Assert.Equal([0, 0], Count());

        // As UTF-16 and as UTF-8. The start alone, as a copy may miss what was typed last.
        int[] Count() =>
            ProcessMemory.Count(
                [.. masked[..16].SelectMany(letter => new[] { letter, Mask })],
                masked[..16]
            );
    }

    private string? Notice =>
        First
            .GetVisualParent()!
            .GetVisualChildren()
            .OfType<TextBlock>()
            .Where(block => block.IsVisible)
            .Select(block => block.Text)
            .SingleOrDefault();

    private IEnumerable<string> Answer() =>
        Assert.Single(_answers)!.Select(answer => answer.Span.ToString());

    private void Type(string text)
    {
        foreach (var letter in text)
        {
            _window.KeyTextInput(letter.ToString());
        }
    }

    private void Press(PhysicalKey key)
    {
        _window.KeyPressQwerty(key, RawInputModifiers.None);
        _window.KeyReleaseQwerty(key, RawInputModifiers.None);
    }
}
