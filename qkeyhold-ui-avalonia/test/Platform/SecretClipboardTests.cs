using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.App.Log;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;
using QKeyhold.Ui.Platform;

namespace QKeyhold.Ui.Tests.Platform;

public sealed class SecretClipboardTests
{
    private readonly FakeSystemClipboard _system = new();

    /// <summary>The names are fixed by the systems and the programs that follow them.</summary>
    [AvaloniaTheory]
    [InlineData(
        "windows",
        "ExcludeClipboardContentFromMonitorProcessing=00000000 CanIncludeInClipboardHistory=00000000 CanUploadToCloudClipboard=00000000"
    )]
    [InlineData("mac", "org.nspasteboard.ConcealedType=31")]
    [InlineData("linux", "x-kde-passwordManagerHint=736563726574")]
    public async Task Each_system_gets_its_marks_beside_the_text(string system, string expected)
    {
        OsTraits os = system switch
        {
            "windows" => new WindowsTraits(),
            "mac" => new MacTraits(),
            _ => new LinuxTraits(),
        };
        var clipboard = Create(os);

        Assert.True(await PutAsync(clipboard, "mock"));

        Assert.Equal("mock", await _system.PasteAsync());
        var data = _system.Data!;
        Assert.IsAssignableFrom<IDataTransfer>(data);
        Assert.Equal(DataFormat.Text, data.Formats[0]);
        var marks = new List<string>();
        foreach (var format in data.Formats.Skip(1).Cast<DataFormat<byte[]>>())
        {
            Assert.Equal(DataFormatKind.Platform, format.Kind);
            var content = await data.TryGetValueAsync(format);
            marks.Add($"{format.Identifier}={Convert.ToHexString(content!)}");
        }
        Assert.Equal(expected, string.Join(' ', marks));
        Assert.True(await ClearAsync(clipboard));
    }

    [AvaloniaFact]
    public async Task A_clearing_empties_the_clipboard_and_the_value()
    {
        var clipboard = Create();
        using var value = new SecretText("mock");
        await PutAsync(clipboard, value);
        var data = _system.Data!;

        Assert.True(await ClearAsync(clipboard));

        Assert.Null(_system.Data);
        Assert.Throws<ObjectDisposedException>(() => value.Span.Length);
        // A program that still has the object gets nothing.
        Assert.Equal("", await data.TryGetTextAsync());
        // A second one has nothing to do.
        Assert.True(await ClearAsync(clipboard));
        Assert.Equal(1, _system.Cleared);
    }

    [AvaloniaFact]
    public async Task What_another_program_copied_stays_and_the_value_is_cleared()
    {
        var clipboard = Create();
        using var value = new SecretText("mock");
        await PutAsync(clipboard, value);
        _system.CopyElsewhere("of the user");

        Assert.True(await ClearAsync(clipboard));

        Assert.Equal("of the user", await _system.PasteAsync());
        Assert.Equal(0, _system.Cleared);
        Assert.Throws<ObjectDisposedException>(() => value.Span.Length);
    }

    /// <summary>Another text of this program, as the details for an issue, is no secret to clear.</summary>
    [AvaloniaFact]
    public async Task Another_text_of_this_program_stays()
    {
        var clipboard = Create();
        await PutAsync(clipboard, "mock");
#pragma warning disable CA2000 // It holds nothing to dispose.
        var other = new DataTransfer();
#pragma warning restore CA2000
        other.Add(DataTransferItem.CreateText("details"));
        await _system.SetDataAsync(other);

        Assert.True(await ClearAsync(clipboard));

        Assert.Equal("details", await _system.PasteAsync());
    }

    /// <summary>A lock comes while the system still takes the value.</summary>
    [AvaloniaFact]
    public async Task A_clearing_overtakes_a_copy_on_its_way()
    {
        var clipboard = Create();
        _system.Gate = new TaskCompletionSource();
        var put = PutAsync(clipboard, "mock");
        var clear = ClearAsync(clipboard);
        Assert.False(put.IsCompleted);

        _system.Gate.SetResult();

        Assert.False(await put);
        Assert.True(await clear);
        Assert.Null(_system.Data);
    }

    [AvaloniaFact]
    public async Task Of_two_copies_the_second_stays()
    {
        var clipboard = Create();
        _system.Gate = new TaskCompletionSource();
        using var one = new SecretText("one");
        using var two = new SecretText("two");
#pragma warning disable CA2025 // Both are awaited below.
        var (first, second) = (PutAsync(clipboard, one), PutAsync(clipboard, two));
#pragma warning restore CA2025

        _system.Gate.SetResult();

        Assert.False(await first);
        Assert.True(await second);
        Assert.Equal("two", await _system.PasteAsync());
        Assert.Throws<ObjectDisposedException>(() => one.Span.Length);
        await ClearAsync(clipboard);
        Assert.Throws<ObjectDisposedException>(() => two.Span.Length);
    }

    [AvaloniaTheory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task A_clearing_tries_three_times(int failures, bool expected)
    {
        var clipboard = Create();
        await PutAsync(clipboard, "mock");
        _system.Failures = failures;

        Assert.Equal(expected, await ClearAsync(clipboard));

        Assert.Equal(expected, _system.Data is null);
        // Without the clearing the text is empty all the same, where the system asks for it late.
        Assert.Equal(expected ? null : "", await _system.PasteAsync());
    }

    [AvaloniaFact]
    public async Task A_copy_that_fails_clears_the_value()
    {
        var clipboard = Create();
        _system.Failures = 1;
        using var value = new SecretText("mock");

        Assert.False(await PutAsync(clipboard, value));

        Assert.Throws<ObjectDisposedException>(() => value.Span.Length);
        Assert.Null(_system.Data);
        Assert.True(await PutAsync(clipboard, "next"));
        await ClearAsync(clipboard);
    }

    [AvaloniaFact]
    public async Task A_system_without_a_clipboard_is_a_failure()
    {
        var clipboard = new SecretClipboard(() => null, [], Tasks());

        Assert.False(await PutAsync(clipboard, "mock"));
        // Nothing was given away.
        Assert.True(await ClearAsync(clipboard));
    }

    /// <summary>After a paste the system has a copy, which an empty value does not take back.</summary>
    [AvaloniaFact]
    public async Task A_clearing_that_failed_is_tried_again_by_the_next_one()
    {
        var clipboard = Create();
        await PutAsync(clipboard, "mock");
        _system.Render();
        _system.Failures = 3;
        Assert.False(await ClearAsync(clipboard));
        Assert.Equal("mock", _system.Rendered);

        Assert.True(await ClearAsync(clipboard));

        Assert.Null(_system.Rendered);
        Assert.Equal(1, _system.Cleared);
        // Now there is nothing left to do.
        Assert.True(await ClearAsync(clipboard));
        Assert.Equal(1, _system.Cleared);
    }

    [AvaloniaFact]
    public async Task After_a_clearing_that_failed_the_copy_of_another_program_stays()
    {
        var clipboard = Create();
        await PutAsync(clipboard, "mock");
        _system.Failures = 3;
        Assert.False(await ClearAsync(clipboard));
        _system.CopyElsewhere("of the user");

        Assert.True(await ClearAsync(clipboard));

        Assert.Equal("of the user", await _system.PasteAsync());
        Assert.Equal(0, _system.Cleared);
    }

    [AvaloniaFact]
    public async Task When_a_second_copy_fails_the_first_can_be_cleared()
    {
        var clipboard = Create();
        await PutAsync(clipboard, "first");
        _system.Render();
        _system.Failures = 1;
        Assert.False(await PutAsync(clipboard, "second"));
        Assert.Equal("first", _system.Rendered);

        Assert.True(await ClearAsync(clipboard));

        Assert.Null(_system.Rendered);
        Assert.Null(_system.Data);
    }

    /// <summary>The toolkit puts what the mouse selects in a search on a clipboard of its own on X11.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_clearing_takes_the_selected_text_back_too(bool isOurs)
    {
        var selection = new FakeSystemClipboard();
        var clipboard = new SecretClipboard(() => _system, [], Tasks(), () => selection);
#pragma warning disable CA2000 // It holds nothing to dispose.
        var selected = new DataTransfer();
#pragma warning restore CA2000
        selected.Add(DataTransferItem.CreateText("mock search"));
        await selection.SetDataAsync(selected);
        if (!isOurs)
        {
            selection.CopyElsewhere("of the user");
        }

        // Also without a copied value.
        Assert.True(await ClearAsync(clipboard));

        Assert.Equal(isOurs ? null : "of the user", await selection.PasteAsync());
    }

    /// <summary>No string is made before a program asks for the text.</summary>
    [AvaloniaFact]
    public async Task The_text_becomes_a_string_only_when_it_is_asked_for()
    {
        var clipboard = Create();
        await PutAsync(clipboard, "mock");
        var data = _system.Data!;

        var (first, second) = (await data.TryGetTextAsync(), await data.TryGetTextAsync());

        Assert.Equal("mock", first);
        Assert.NotSame(first, second);
        await ClearAsync(clipboard);
    }

    private static UiTasks Tasks() => new(new UiActivity(), NullLogger.Instance);

    private SecretClipboard Create(OsTraits? os = null) =>
        new(() => _system, (os ?? new LinuxTraits()).ClipboardMarks, Tasks());

#pragma warning disable CA2000 // The clipboard disposes it.
    private static Task<bool> PutAsync(SecretClipboard clipboard, string text) =>
        PutAsync(clipboard, new SecretText(text));
#pragma warning restore CA2000

    private static Task<bool> PutAsync(SecretClipboard clipboard, SecretText value)
    {
        var done = new TaskCompletionSource<bool>();
        clipboard.Put(value, done.SetResult);
        return done.Task.Bounded();
    }

    private static Task<bool> ClearAsync(SecretClipboard clipboard)
    {
        var done = new TaskCompletionSource<bool>();
        clipboard.Clear(done.SetResult);
        return done.Task.Bounded();
    }
}
