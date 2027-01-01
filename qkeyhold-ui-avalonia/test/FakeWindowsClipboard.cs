using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Tests;

/// <summary>What Windows itself answers about the clipboard of the test.</summary>
/// <param name="system">The clipboard as the toolkit sees it.</param>
internal sealed class FakeWindowsClipboard(FakeSystemClipboard system) : IWindowsClipboardCalls
{
    private const int _ownWindow = 1;
    private const int _otherWindow = 2;
    private string _mark = "";

    /// <summary>The system gives no answer, for as long as it is set.</summary>
    internal bool IsSilent { get; set; }

    /// <summary>How often the program found it open elsewhere.</summary>
    internal int Refused { get; private set; }

    public int Error { get; private set; }

    public uint Register(string format)
    {
        _mark = format;
        return 0xC001;
    }

    public nint Owner()
    {
        Error = IsSilent ? 5 : 0;
        return IsSilent || system.Data is null ? 0
            : system.IsOurs ? _ownWindow
            : _otherWindow;
    }

    public int ProcessOf(nint window) => Environment.ProcessId + (window == _ownWindow ? 0 : 1);

    public bool Has(uint format)
    {
        Error = 0;
        return system.Data!.Formats.Any(each => each.Identifier == _mark);
    }

    public bool Open()
    {
        if (!system.IsHeld)
        {
            return true;
        }
        Refused++;
        Error = 5;
        return false;
    }

    public bool Empty()
    {
        system.Empty();
        return true;
    }

    public void Close() => Error = 0;
}
