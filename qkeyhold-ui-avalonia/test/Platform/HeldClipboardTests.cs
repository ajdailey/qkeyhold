using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.Log;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Platform;

namespace QKeyhold.Ui.Tests.Platform;

/// <summary>A clipboard of Windows that another program has open at the wrong moment.</summary>
public sealed class HeldClipboardTests
{
    private const string _unknown = "unknown";
    private const string _ours = "ours";
    private const string _foreign = "foreign";

    private readonly FakeSystemClipboard _system = new();
    private readonly FakeWindowsClipboard _calls;
    private readonly TimerClock _clock = new();
    private readonly SecretClipboard _clipboard;

    public HeldClipboardTests()
    {
        _calls = new FakeWindowsClipboard(_system);
        var os = new WindowsTraits();
        var marked = new WindowsClipboard(_calls, os.ClipboardMarks[0].Format);
        _clipboard = new SecretClipboard(
            () => _system,
            os.ClipboardMarks,
            new UiTasks(new UiActivity(), NullLogger.Instance),
            marked: () => marked,
            clock: _clock
        );
    }

    /// <summary>The system has a copy of its own since the paste, which an empty value does not take back.</summary>
    [AvaloniaFact]
    public async Task A_pasted_value_goes_once_the_other_program_lets_go()
    {
        await PutAsync("mock");
        _system.Render();
        _system.IsHeld = true;

        Assert.False(await ClearAsync());
        Assert.False(await ClearAsync());

        Assert.Equal("mock", _system.Rendered);
        Assert.Equal(2 * SecretClipboard.MarkedTries, _calls.Refused);
        _system.IsHeld = false;
        Assert.True(await ClearAsync());
        Assert.Null(_system.Rendered);
        Assert.Equal(1, _system.Cleared);
        // Now there is nothing left to do.
        _system.IsHeld = true;
        Assert.True(await ClearAsync());
    }

    [AvaloniaFact]
    public async Task A_short_hold_is_no_failure()
    {
        await PutAsync("mock");
        _system.IsHeld = true;
        var clear = StartClear();
        Assert.False(clear.IsCompleted);
        Assert.Equal(1, _clock.Waiting);

        _system.IsHeld = false;

        Assert.True(await EndAsync(clear));
        Assert.Equal(1, _calls.Refused);
        Assert.Null(_system.Data);
    }

    [AvaloniaTheory]
    [InlineData(_unknown, _ours, _foreign)]
    [InlineData(_unknown, _foreign, _ours)]
    [InlineData(_ours, _unknown, _foreign)]
    [InlineData(_ours, _foreign, _unknown)]
    [InlineData(_foreign, _unknown, _ours)]
    [InlineData(_foreign, _ours, _unknown)]
    public async Task Each_answer_counts_in_every_order(params string[] answers)
    {
        foreach (var answer in answers)
        {
            await PutAsync("mock");
            _system.Render();
            var cleared = _system.Cleared;
            _calls.IsSilent = answer == _unknown;
            if (answer == _foreign)
            {
                _system.CopyElsewhere("of the user");
            }

            Assert.Equal(answer != _unknown, await ClearAsync());

            Assert.Equal(answer == _unknown ? "mock" : null, _system.Rendered);
            Assert.Equal(cleared + (answer == _ours ? 1 : 0), _system.Cleared);
            if (answer == _foreign)
            {
                Assert.Equal("of the user", await _system.PasteAsync());
            }
        }
    }

    /// <summary>Without a new copy between the two.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_not_known_is_asked_again(bool isForeign)
    {
        await PutAsync("mock");
        _system.Render();
        _calls.IsSilent = true;
        Assert.False(await ClearAsync());
        if (isForeign)
        {
            _system.CopyElsewhere("of the user");
        }
        _calls.IsSilent = false;

        Assert.True(await ClearAsync());

        Assert.Equal(isForeign ? "of the user" : null, await _system.PasteAsync());
        Assert.Null(_system.Rendered);
    }

    /// <summary>The details for an issue have no mark.</summary>
    [AvaloniaFact]
    public async Task A_text_of_this_program_without_the_mark_stays()
    {
        await PutAsync("mock");
#pragma warning disable CA2000 // It holds nothing to dispose.
        var other = new DataTransfer();
#pragma warning restore CA2000
        other.Add(DataTransferItem.CreateText("details"));
        await _system.SetDataAsync(other);

        Assert.True(await ClearAsync());

        Assert.Equal("details", await _system.PasteAsync());
    }

#pragma warning disable CA2000 // The clipboard disposes it.
    private async Task PutAsync(string text)
    {
        var done = new TaskCompletionSource<bool>();
        _clipboard.Put(new SecretText(text), done.SetResult);
        Assert.True(await done.Task.Bounded());
    }
#pragma warning restore CA2000

    private Task<bool> ClearAsync() => EndAsync(StartClear());

    private Task<bool> StartClear()
    {
        var done = new TaskCompletionSource<bool>();
        _clipboard.Clear(done.SetResult);
        return done.Task;
    }

    private async Task<bool> EndAsync(Task<bool> clear)
    {
        await Wait.Until(() =>
        {
            _clock.Advance(TimeSpan.FromMilliseconds(100));
            return clear.IsCompleted;
        });
        return await clear;
    }
}
