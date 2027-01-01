using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>Takes marked data back from a clipboard of Windows that the test plays.</summary>
public sealed class WindowsClipboardTests
{
    private const string _unknown = "unknown";
    private const string _ours = "ours";
    private const string _gone = "gone";

    private readonly FakeCalls _calls = new();

    /// <summary>Another program can come between the first answer and the opening. The second alone decides.</summary>
    [Theory]
    [InlineData(_unknown, _unknown, false, false)]
    [InlineData(_unknown, _ours, true, true)]
    [InlineData(_unknown, _gone, true, false)]
    [InlineData(_ours, _unknown, false, false)]
    [InlineData(_ours, _ours, true, true)]
    [InlineData(_ours, _gone, true, false)]
    public void Only_what_is_ours_while_it_is_open_is_emptied(
        string first,
        string second,
        bool isDone,
        bool isEmptied
    )
    {
        _calls.Set(first);
        _calls.BeforeOpen = () => _calls.Set(second);

        var reason = Create().TakeBack();

        Assert.Equal(isDone, reason is null);
        Assert.Equal(isEmptied ? 1 : 0, _calls.Emptied);
        Assert.Equal(1, _calls.Opened);
        Assert.False(_calls.IsOpen);
    }

    [Fact]
    public void A_clipboard_of_another_program_is_not_even_opened()
    {
        _calls.Set(_gone);

        Assert.Null(Create().TakeBack());

        Assert.Equal(0, _calls.Opened);
    }

    [Theory]
    [InlineData(_unknown)]
    [InlineData(_ours)]
    public void A_clipboard_that_cannot_be_opened_is_a_failure(string answer)
    {
        _calls.Set(answer);
        _calls.IsHeld = true;
        var clipboard = Create();

        Assert.Equal("opening gave error 5", clipboard.TakeBack());

        Assert.Equal(0, _calls.Emptied);
        _calls.IsHeld = false;
        _calls.Set(_ours);
        Assert.Null(clipboard.TakeBack());
        Assert.Equal(1, _calls.Emptied);
    }

    [Fact]
    public void A_refused_emptying_is_a_failure_and_closes_the_clipboard()
    {
        _calls.Set(_ours);
        _calls.RefusesEmpty = true;

        Assert.Equal("emptying gave error 5", Create().TakeBack());

        Assert.False(_calls.IsOpen);
    }

    /// <summary>Each answer that is missing, one at a time.</summary>
    [Fact]
    public void A_missing_answer_is_not_taken_for_a_no()
    {
        var clipboard = Create();
        _calls.Set(_ours);
        Assert.Equal(ClipboardHold.Ours, clipboard.Ask());

        _calls.OwnerProcess = 0;
        Assert.Equal(ClipboardHold.Unknown, clipboard.Ask());

        _calls.Set(_ours);
        _calls.HasMark = false;
        Assert.Equal(ClipboardHold.Gone, clipboard.Ask());
        _calls.FormatError = 5;
        Assert.Equal(ClipboardHold.Unknown, clipboard.Ask());

        _calls.Window = 0;
        Assert.Equal(ClipboardHold.Gone, clipboard.Ask());
        _calls.OwnerError = 5;
        Assert.Equal(ClipboardHold.Unknown, clipboard.Ask());
    }

    [Fact]
    public void A_mark_without_a_number_is_registered_again()
    {
        var clipboard = Create();
        _calls.Set(_ours);
        _calls.Format = 0;
        Assert.Equal(ClipboardHold.Unknown, clipboard.Ask());

        _calls.Format = 0xC001;
        Assert.Equal(ClipboardHold.Ours, clipboard.Ask());
        Assert.Equal("mock mark", _calls.Registered);
    }

    private WindowsClipboard Create() => new(_calls, "mock mark");

    /// <summary>
    /// Behaves as Windows does: who has it open changes neither the owner nor the formats, and no other program
    /// changes them while this one has it open.
    /// </summary>
    private sealed class FakeCalls : IWindowsClipboardCalls
    {
        internal uint Format { get; set; } = 0xC001;
        internal nint Window { get; set; }
        internal int OwnerProcess { get; set; }
        internal int OwnerError { get; set; }
        internal bool HasMark { get; set; }
        internal int FormatError { get; set; }
        internal bool IsHeld { get; set; }
        internal bool RefusesEmpty { get; set; }
        internal Action BeforeOpen { get; set; } = () => { };
        internal bool IsOpen { get; private set; }
        internal int Opened { get; private set; }
        internal int Emptied { get; private set; }
        internal string? Registered { get; private set; }

        public int Error { get; private set; }

        internal void Set(string answer)
        {
            (Window, OwnerError) = answer == _unknown ? (0, 5) : (7, 0);
            OwnerProcess = Environment.ProcessId + (answer == _ours ? 0 : 1);
            (HasMark, FormatError) = (true, 0);
        }

        public uint Register(string format)
        {
            Registered = format;
            Error = Format == 0 ? 5 : 0;
            return Format;
        }

        public nint Owner()
        {
            Error = OwnerError;
            return Window;
        }

        public int ProcessOf(nint window)
        {
            Assert.Equal(Window, window);
            Error = OwnerProcess == 0 ? 1400 : 0;
            return OwnerProcess;
        }

        public bool Has(uint format)
        {
            Assert.Equal(Format, format);
            Error = HasMark ? 0 : FormatError;
            return HasMark;
        }

        public bool Open()
        {
            Assert.False(IsOpen);
            Error = IsHeld ? 5 : 0;
            if (IsHeld)
            {
                return false;
            }
            BeforeOpen();
            Opened++;
            IsOpen = true;
            return true;
        }

        public bool Empty()
        {
            Assert.True(IsOpen);
            Error = RefusesEmpty ? 5 : 0;
            if (RefusesEmpty)
            {
                return false;
            }
            Emptied++;
            return true;
        }

        public void Close()
        {
            Assert.True(IsOpen);
            IsOpen = false;
            // As the real one, it forgets the error before.
            Error = 0;
        }
    }
}
