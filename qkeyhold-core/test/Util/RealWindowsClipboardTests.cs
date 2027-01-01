using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>
/// The real calls of Windows. Every run only reads, and reads no content. The explicit tests replace what is on
/// the clipboard: name them only in a virtual machine or in an account made for tests.
/// </summary>
public sealed class RealWindowsClipboardTests
{
    private const string _mark = "QKeyhold mock mark";
    private const uint _text = 13;
    private const uint _movable = 0x0002;

    private readonly WindowsClipboardCalls _calls = new();

    [Fact]
    public void The_system_answers_without_an_open_clipboard()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these calls.");
        var format = _calls.Register(_mark);
        Assert.InRange(format, 0xC000u, 0xFFFFu);
        Assert.Equal(format, _calls.Register(_mark));

        // No program puts this format there, and that is no failure.
        Assert.False(_calls.Has(format));
        Assert.Equal(0, _calls.Error);
        Assert.Equal(0, _calls.ProcessOf(0));
        // This process has copied nothing.
        Assert.Equal(ClipboardHold.Gone, new WindowsClipboard(_calls, _mark).Ask());
    }

    [Fact]
    public void A_window_for_messages_is_gone_after_the_dispose()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these calls.");
        nint number;
        using (var window = WindowsMessageWindow.Create())
        {
            Assert.False(window.IsInvalid, $"error {_calls.Error}");
            number = window.DangerousGetHandle();
            Assert.Equal(Environment.ProcessId, _calls.ProcessOf(number));
        }
        Assert.Equal(0, _calls.ProcessOf(number));
    }

    [Fact(Explicit = true)]
    public Task Marked_data_is_taken_back_from_the_real_clipboard() => OnOneThread(TakeBack);

    [Fact(Explicit = true)]
    public Task Nobody_else_gets_in_while_it_is_open() => OnOneThread(KeepOthersOut);

    /// <summary>A window and an open clipboard belong to one thread, which an await would leave.</summary>
    private static async Task OnOneThread(Action action)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these calls.");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.Start();
        await Task.Run(thread.Join, TestContext.Current.CancellationToken);

        Assert.Null(failure);
    }

    private void TakeBack()
    {
        var clipboard = new WindowsClipboard(_calls, _mark);
        var format = _calls.Register(_mark);
        using var window = WindowsMessageWindow.Create();
        Assert.False(window.IsInvalid, $"error {_calls.Error}");

        // Another program has it open, with a window or without one, and then lets go.
        foreach (var hasWindow in new[] { true, false })
        {
            Put(window, "mock one", format);
            WhileHeld(hasWindow, () =>
            {
                Assert.Equal(ClipboardHold.Ours, clipboard.Ask());
                Assert.Equal("opening gave error 5", clipboard.TakeBack());
                AssertFreesWindows(() => Assert.False(_calls.Open()));
            });
            Assert.True(_calls.Has(_text));
            TakeBack(clipboard);
            Assert.False(_calls.Has(_text));
        }

        // An empty clipboard without an owner is an answer, not a failure.
        Assert.Equal(0, _calls.Owner());
        Assert.Equal(0, _calls.Error);
        Assert.Equal(ClipboardHold.Gone, clipboard.Ask());

        // A text of this process without the mark stays.
        Put(window, "mock two", null);
        TakeBack(clipboard);
        Assert.True(_calls.Has(_text));

        // So does the text of another program.
        Put(window, "mock three", format);
        CopyElsewhere("mock four");
        Assert.Equal(ClipboardHold.Gone, clipboard.Ask());
        TakeBack(clipboard);
        Assert.True(_calls.Has(_text));
    }

    private void KeepOthersOut()
    {
        Open(_calls.Open);
        try
        {
            Assert.Equal(5, TryElsewhere(hasWindow: true));
            Assert.Equal(5, TryElsewhere(hasWindow: false));
            Assert.True(_calls.Empty(), $"error {_calls.Error}");
            Assert.Equal(5, TryElsewhere(hasWindow: false));
        }
        finally
        {
            _calls.Close();
        }
        AssertFreesWindows(() =>
        {
            Open(_calls.Open);
            _calls.Close();
        });
    }

    /// <summary>Opens the clipboard once the system's own programs, which look at each change, let go.</summary>
    private static void Open(Func<bool> open) =>
        Assert.True(SpinWait.SpinUntil(open, TestSettings.Bound), "not opened");

    /// <summary>Tries again as the program does.</summary>
    private static void TakeBack(WindowsClipboard clipboard)
    {
        string? reason = null;
        SpinWait.SpinUntil(() => (reason = clipboard.TakeBack()) is null, TestSettings.Bound);
        Assert.Null(reason);
    }

    /// <summary>Repeats an action, which must not leave a window behind each time.</summary>
    private static void AssertFreesWindows(Action action)
    {
        const int rounds = 50;
        const uint userObjects = 1;
        using var process = Process.GetCurrentProcess();
        // With one the count is above 0, which would be a failure of the call.
        using var window = WindowsMessageWindow.Create();
        var before = GetGuiResources(process.SafeHandle, userObjects);
        Assert.NotEqual(0u, before);
        for (var i = 0; i < rounds; i++)
        {
            action();
        }
        Assert.InRange(GetGuiResources(process.SafeHandle, userObjects), 1u, before + rounds - 1);
    }

    private void Put(WindowsMessageWindow window, string text, uint? mark)
    {
        Open(() => OpenClipboard(window.DangerousGetHandle()));
        try
        {
            Assert.True(_calls.Empty());
            Set(_text, Encoding.Unicode.GetBytes(text + '\0'));
            if (mark is { } format)
            {
                Set(format, new byte[4]);
            }
        }
        finally
        {
            _calls.Close();
        }
    }

    private static void Set(uint format, byte[] content)
    {
        var memory = GlobalAlloc(_movable, (nuint)content.Length);
        Assert.NotEqual(0, memory);
        var place = GlobalLock(memory);
        Assert.NotEqual(0, place);
        Marshal.Copy(content, 0, place, content.Length);
        GlobalUnlock(memory);
        // The system owns the memory now.
        Assert.NotEqual(0, SetClipboardData(format, memory));
    }

    /// <summary>Has the clipboard open on another thread meanwhile.</summary>
    private static void WhileHeld(bool hasWindow, Action action)
    {
        using var held = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        var holder = new Thread(() => SpinWait.SpinUntil(HasHeld, TestSettings.Bound));
        holder.Start();
        try
        {
            Assert.True(held.Wait(TestSettings.Bound), "not opened");
            action();
        }
        finally
        {
            end.Set();
            holder.Join();
        }

        bool HasHeld() => OpenOnThisThread(hasWindow, Hold) == 0;

        void Hold()
        {
            held.Set();
            end.Wait(TestSettings.Bound);
        }
    }

    /// <summary>Opens and closes the clipboard on another thread.</summary>
    /// <returns>The error, or 0 when it got in.</returns>
    private static int TryElsewhere(bool hasWindow)
    {
        var error = -1;
        var other = new Thread(() => error = OpenOnThisThread(hasWindow, () => { }));
        other.Start();
        other.Join();
        return error;
    }

    /// <summary>
    /// Opens the clipboard as another program does. The system tells two threads apart as it does two programs.
    /// </summary>
    /// <returns>The error, or 0 when it was open during the action.</returns>
    private static int OpenOnThisThread(bool hasWindow, Action action)
    {
        using var window = hasWindow ? WindowsMessageWindow.Create() : null;
        if (window is { IsInvalid: true } || !OpenClipboard(window?.DangerousGetHandle() ?? 0))
        {
            return Marshal.GetLastPInvokeError();
        }
        try
        {
            action();
            return 0;
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static void CopyElsewhere(string text)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "clip.exe"))
        {
            RedirectStandardInput = true,
        };
        using var clip = Process.Start(start)!;
        clip.StandardInput.Write(text);
        clip.StandardInput.Close();
        // The program can tell the window of this thread first that its text goes.
        Assert.True(
            SpinWait.SpinUntil(
                () =>
                {
                    PeekMessage(new byte[64], 0, 0, 0, 0);
                    return clip.HasExited;
                },
                TestSettings.Bound
            )
        );
        Assert.Equal(0, clip.ExitCode);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(nint window);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    /// <summary>Lets the messages in that other programs wait with. The place is larger than a MSG.</summary>
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(
        [Out] byte[] message,
        nint window,
        uint first,
        uint last,
        uint remove
    );

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetGuiResources(SafeProcessHandle process, uint kind);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint SetClipboardData(uint format, nint memory);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GlobalAlloc(uint flags, nuint size);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint GlobalLock(nint memory);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(nint memory);
}
