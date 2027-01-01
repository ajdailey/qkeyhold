using Avalonia.Input;
using Avalonia.Input.Platform;

namespace QKeyhold.Ui.Tests;

/// <summary>A clipboard of the test alone, which behaves as those of the systems do for the toolkit.</summary>
internal sealed class FakeSystemClipboard : IClipboard
{
    private IAsyncDataTransfer? _data;
    private bool _isForgotten;

    /// <summary>What is there, or null.</summary>
    internal IAsyncDataTransfer? Data => _data;

    /// <summary>The copy of the system itself, or null. Windows makes one for a paste, macOS at the copy.</summary>
    internal string? Rendered { get; private set; }

    /// <summary>Whether this program has put it there.</summary>
    internal bool IsOurs { get; private set; }

    /// <summary>How many of the next calls fail, as while another program holds the clipboard.</summary>
    internal int Failures { get; set; }

    /// <summary>
    /// Another program has the clipboard open, as on Windows. The toolkit then takes its own data for foreign,
    /// and does not ask again.
    /// </summary>
    internal bool IsHeld { get; set; }

    /// <summary>Holds up the next calls until it ends, or null.</summary>
    internal TaskCompletionSource? Gate { get; set; }

    internal int Cleared { get; private set; }

    /// <summary>How often this program has copied.</summary>
    internal int Puts { get; private set; }

    public async Task ClearAsync()
    {
        await Enter();
        Empty();
    }

    /// <summary>What the system does for a clearing.</summary>
    internal void Empty()
    {
        Cleared++;
        (_data, IsOurs, Rendered) = (null, false, null);
    }

    public async Task SetDataAsync(IAsyncDataTransfer? dataTransfer)
    {
        await Enter();
        Puts++;
        (_data, IsOurs, Rendered) = (dataTransfer, true, null);
        _isForgotten = false;
    }

    public Task FlushAsync() => throw new NotSupportedException("It would leave a value behind.");

    public Task<IAsyncDataTransfer?> TryGetDataAsync() => Task.FromResult(_data);

    public Task<IAsyncDataTransfer?> TryGetInProcessDataAsync()
    {
        _isForgotten |= IsHeld;
        return Task.FromResult(IsOurs && !_isForgotten ? _data : null);
    }

    /// <summary>Copies a text in another program.</summary>
    internal void CopyElsewhere(string text)
    {
#pragma warning disable CA2000 // It holds nothing to dispose.
        var data = new DataTransfer();
#pragma warning restore CA2000
        data.Add(DataTransferItem.CreateText(text));
        (_data, IsOurs, Rendered) = (data, false, null);
    }

    /// <summary>Pastes, as another program does.</summary>
    internal async Task<string?> PasteAsync() => await this.TryGetTextAsync();

    /// <summary>Lets the system take its own copy of the text.</summary>
    internal void Render() => Rendered = ((IDataTransfer)_data!).TryGetText();

    private async Task Enter()
    {
        if (Gate is { } gate)
        {
            await gate.Task;
        }
        if (IsHeld || Failures > 0)
        {
            Failures = Math.Max(0, Failures - 1);
            throw new TimeoutException("mock clipboard in use");
        }
    }
}
