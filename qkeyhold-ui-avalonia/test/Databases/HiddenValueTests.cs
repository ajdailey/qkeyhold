using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using QKeyhold.App.Command;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Ui.Databases;
using QKeyhold.Ui.Dialogs;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>What opens over the main window hides a password that shows.</summary>
public sealed class HiddenValueTests : IDisposable
{
    private readonly DatabaseFixture _fixture = new();

    private bool IsShown =>
        _fixture.Tab.Panes.Details.Parts!.GetVisualDescendants().OfType<ShownSecret>().Any();

    public void Dispose() => _fixture.Dispose();

    [AvaloniaTheory]
    [InlineData(CommandId.Preferences, typeof(PreferencesDialog))]
    [InlineData(CommandId.About, typeof(AboutDialog))]
    public async Task A_dialog_hides_it(CommandId command, Type kind)
    {
        await ShowPassword();

        _fixture.Run(command);

        var dialog = await Opened();
        Assert.IsType(kind, dialog);
        Assert.False(dialog.CanMinimize);
        Assert.False(IsShown);
        dialog.Close();
        // The command shows it again, so the controller knows that it was hidden.
        await ShowAgain();
    }

    /// <summary>A new kind of dialog needs nothing for it. It is hidden before the dialog is on the screen.</summary>
    [AvaloniaFact]
    public async Task Any_dialog_hides_it_before_it_shows()
    {
        await ShowPassword();
        var dialog = new Window();
        bool? wasShown = null;
        dialog.PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowBase.OwnerProperty)
            {
                wasShown ??= IsShown;
            }
        };

        _ = dialog.ShowDialog(_fixture.Window);

        Assert.False(wasShown);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task A_question_hides_it()
    {
        await ShowPassword();

        _fixture.Tab.Ask(new QuestionForm("mock", UiText.ButtonGoOn, UiText.ButtonCancel), _ =>
        { });

        Assert.False(IsShown);
        _fixture.Tab.CloseQuestion();
        await ShowAgain();
    }

    [AvaloniaFact]
    public async Task The_window_to_open_a_file_hides_it_first()
    {
        await ShowPassword();
        bool? wasShown = null;
        _fixture.Storage.Answer = null;
        _fixture.Storage.Opens = () => wasShown = IsShown;

        _fixture.Run(CommandId.Open);

        Assert.False(wasShown);
        await ShowAgain();
    }

    /// <summary>What was typed stays.</summary>
    [AvaloniaFact]
    public async Task The_window_for_a_key_file_hides_a_typed_password_first()
    {
        await _fixture.Choose(_fixture.Write("mock.kdbx", MockContent.Personal()));
        var box = _fixture.Tab.Form.Password.Box;
        _fixture.Type("mock");
        box.IsShown = true;
        bool? wasShown = null;
        _fixture.Storage.Answer = null;
        _fixture.Storage.Opens = () => wasShown = box.IsShown;

        WindowFixture.Click(_fixture.Tab.Form.FindControl<Button>("ChooseButton")!);

        Assert.False(wasShown);
        using var typed = box.Take();
        Assert.Equal(4, typed.Span.Length);
    }

    /// <summary>It stays open beside the main window.</summary>
    [AvaloniaFact]
    public async Task The_log_window_hides_nothing()
    {
        await ShowPassword();

        _fixture.Run(CommandId.ShowLog);

        var log = Assert.IsType<TextWindow>(await Opened());
        Assert.False(log.IsDialog);
        Assert.True(IsShown);
        log.Close();
    }

    [AvaloniaFact]
    public async Task A_copied_password_stays_until_its_time_is_over()
    {
        await ShowPassword();
        _fixture.Run(CommandId.CopyPassword);
        var countdown = _fixture.Window.FindControl<TextBlock>("CountdownText")!;
        await Wait.Until(() => countdown.IsVisible);

        _fixture.Run(CommandId.About);
        var dialog = await Opened();

        Assert.False(IsShown);
        Assert.Equal("mock-12", await _fixture.Clipboard.PasteAsync());
        Assert.True(countdown.IsVisible);
        dialog.Close();
    }

    private async Task ShowPassword()
    {
        await _fixture.Open(MockContent.Personal());
        _fixture.Entries.Choose(0);
        await _fixture.Details("nas.example.com");
        await ShowAgain();
    }

    private async Task ShowAgain()
    {
        Assert.False(IsShown);
        _fixture.Run(CommandId.ShowPassword);
        await Wait.Until(() => IsShown);
    }

    private async Task<Window> Opened()
    {
        await Wait.Until(() => _fixture.Window.OwnedWindows.Count > 0);
        return _fixture.Window.OwnedWindows[0];
    }
}
