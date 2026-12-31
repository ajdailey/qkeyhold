using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

public sealed class SecureKeyboardTests : IDisposable
{
    private readonly FakeSecureInput _input = new();
    private readonly List<string> _failures = [];
    private readonly SecureKeyboard _keyboard;
    private readonly SecureKeyboardUse _use;
    private readonly object _one = new();
    private readonly object _other = new();

    public SecureKeyboardTests()
    {
        _keyboard = new SecureKeyboard(_input);
        _use = _keyboard.Start(_failures.Add);
    }

    public void Dispose() => _use.Dispose();

    [Fact]
    public void It_is_on_once_while_a_field_needs_it()
    {
        _keyboard.Set(_one, true);
        _keyboard.Set(_one, true);
        _keyboard.Set(_other, true);
        Assert.Equal((1, 1), (_input.Count, _input.Calls));

        _keyboard.Set(_one, false);
        Assert.Equal(1, _input.Count);
        _keyboard.Set(_other, false);
        _keyboard.Set(_other, false);
        Assert.Equal((0, 2), (_input.Count, _input.Calls));
        Assert.Empty(_failures);
    }

    [Fact]
    public void It_does_nothing_before_the_start_and_after_the_end()
    {
        var keyboard = new SecureKeyboard(_input);
        keyboard.Set(_one, true);
        Assert.Equal(0, _input.Calls);

        using var use = keyboard.Start(_failures.Add);
        Assert.Equal(1, _input.Count);
        Assert.Throws<InvalidOperationException>(() => keyboard.Start(_failures.Add));
        use.Dispose();
        Assert.Equal(0, _input.Count);

        keyboard.Set(_one, true);
        keyboard.Miss("mock");
        use.Dispose();
        Assert.Empty(_failures);
        Assert.Equal((0, 2), (_input.Count, _input.Calls));
    }

    [Fact]
    public void A_failure_is_told_once_and_the_next_field_tries_again()
    {
        _input.Result = () => -50;
        _keyboard.Set(_one, true);
        _input.Result = () => throw new EntryPointNotFoundException("mock");
        _keyboard.Set(_one, false);
        _keyboard.Set(_one, true);
        Assert.Equal(["status -50"], _failures);
        // It never came on, so nothing had to be taken back.
        Assert.Equal((0, 2), (_input.Count, _input.Calls));

        _input.Result = () => 0;
        _keyboard.Set(_other, true);
        Assert.Equal(1, _input.Count);
    }

    [Fact]
    public void An_exception_is_told_by_its_type_alone()
    {
        _input.Result = () => throw new EntryPointNotFoundException("mock");

        _keyboard.Set(_one, true);

        Assert.Equal([nameof(EntryPointNotFoundException)], _failures);
    }

    [Fact]
    public void A_field_that_cannot_tell_counts_as_the_first_failure()
    {
        _keyboard.Miss("mock");
        _keyboard.Miss("other");
        _input.Result = () => -50;
        _keyboard.Set(_one, true);

        Assert.Equal(["mock"], _failures);
    }

    [Fact]
    public void Turning_it_off_is_tried_again_after_a_failure()
    {
        _keyboard.Set(_one, true);
        _input.Result = () => -50;
        _keyboard.Set(_one, false);
        Assert.Equal(1, _input.Count);

        _input.Result = () => 0;
        _use.Dispose();

        Assert.Equal(0, _input.Count);
    }

    /// <summary>The real switch is not used: on macOS it would act on the user's keyboard.</summary>
    [Fact]
    public void A_system_without_the_switch_reports_no_failure()
    {
        foreach (var os in new OsTraits[] { new LinuxTraits(), new WindowsTraits() })
        {
            Assert.Same(os.SecureKeyboard, os.SecureKeyboard);
            using var use = os.SecureKeyboard.Start(_failures.Add);
            os.SecureKeyboard.Set(_one, true);
            os.SecureKeyboard.Miss("mock");
        }

        Assert.Empty(_failures);
    }

    [Fact]
    public void Only_macOS_calls_the_system()
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "It would act on the user's keyboard");
        var keyboard = new MacTraits().SecureKeyboard;
        using var use = keyboard.Start(_failures.Add);

        keyboard.Set(_one, true);

        Assert.Equal([nameof(DllNotFoundException)], _failures);
    }
}
