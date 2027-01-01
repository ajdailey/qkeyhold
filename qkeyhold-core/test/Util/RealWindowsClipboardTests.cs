using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>
/// The real calls of Windows. Every run only reads, and reads no content. The explicit test replaces what is on
/// the clipboard: name it only in a virtual machine or in an account made for tests.
/// </summary>
public sealed class RealWindowsClipboardTests
{
    private const string _mark = "QKeyhold mock mark";
    private const uint _text = 13;
    private const uint _movable = 0x0002;

    /// <summary>The parent of a window that only gets messages.</summary>
    private const nint _messagesOnly = -3;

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

    [Fact(Explicit = true)]
    public async Task Marked_data_is_taken_back_from_the_real_clipboard()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has these calls.");
        // A window and an open clipboard belong to one thread, which an await would leave.
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                TakeBack();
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
        var window = CreateWindow(0, "STATIC", null, 0, 0, 0, 0, 0, _messagesOnly, 0, 0, 0);
        Assert.NotEqual(0, window);
        try
        {
            // Another program has it open, and then lets go.
            Put(window, "mock one", format);
            Assert.Equal(ClipboardHold.Ours, clipboard.Ask());
            WhileHeld(() =>
            {
                Assert.Equal(ClipboardHold.Ours, clipboard.Ask());
                Assert.StartsWith("opening gave error", clipboard.TakeBack());
            });
            Assert.True(_calls.Has(_text));
            Assert.Null(clipboard.TakeBack());
            Assert.False(_calls.Has(_text));

            // An empty clipboard without an owner is an answer, not a failure.
            Assert.Equal(0, _calls.Owner());
            Assert.Equal(0, _calls.Error);
            Assert.Equal(ClipboardHold.Gone, clipboard.Ask());

            // A text of this process without the mark stays.
            Put(window, "mock two", null);
            Assert.Null(clipboard.TakeBack());
            Assert.True(_calls.Has(_text));

            // So does the text of another program.
            Put(window, "mock three", format);
            CopyElsewhere("mock four");
            Assert.Equal(ClipboardHold.Gone, clipboard.Ask());
            Assert.Null(clipboard.TakeBack());
            Assert.True(_calls.Has(_text));
        }
        finally
        {
            DestroyWindow(window);
        }
    }

    private void Put(nint window, string text, uint? mark)
    {
        Assert.True(OpenClipboard(window), $"error {_calls.Error}");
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

    /// <summary>Opens the clipboard on another thread meanwhile, which the system treats as another program.</summary>
    private void WhileHeld(Action action)
    {
        using var held = new ManualResetEventSlim();
        using var end = new ManualResetEventSlim();
        var isOpen = false;
        var holder = new Thread(() =>
        {
            isOpen = _calls.Open();
            held.Set();
            end.Wait(TestSettings.Bound);
            if (isOpen)
            {
                _calls.Close();
            }
        });
        holder.Start();
        try
        {
            Assert.True(held.Wait(TestSettings.Bound));
            Assert.True(isOpen);
            action();
        }
        finally
        {
            end.Set();
            holder.Join();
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
        Assert.True(clip.WaitForExit(TestSettings.Bound));
        Assert.Equal(0, clip.ExitCode);
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint CreateWindow(
        uint extendedStyle,
        string type,
        string? title,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint module,
        nint parameter
    );

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(nint window);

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
