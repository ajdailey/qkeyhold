using Avalonia.Input;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// A value on the clipboard, with its marks. The toolkit takes a text as a string only, so one is made each
/// time the system or another program asks, and none before. After a dispose the clipboard has an empty text.
/// For the UI thread.
/// </summary>
internal sealed class SecretTransfer : IDataTransfer, IAsyncDataTransfer
{
    private readonly SecretText _value;
    private readonly DataTransferItem _item = new();
    private bool _isDisposed;

    /// <summary>Takes a value, which it disposes.</summary>
    /// <param name="value">The value.</param>
    /// <param name="marks">What the system wants beside it.</param>
    internal SecretTransfer(SecretText value, IReadOnlyList<ClipboardMark> marks)
    {
        _value = value;
        _item.Set(DataFormat.Text, MakeText);
        foreach (var mark in marks)
        {
            _item.Set(DataFormat.CreateBytesPlatformFormat(mark.Format), mark.Content.ToArray());
        }
    }

    /// <inheritdoc cref="IDataTransfer.Formats"/>
    public IReadOnlyList<DataFormat> Formats => _item.Formats;

    IReadOnlyList<IDataTransferItem> IDataTransfer.Items => [_item];

    IReadOnlyList<IAsyncDataTransferItem> IAsyncDataTransfer.Items => [_item];

    /// <summary>Clears the value. Callable more than once: the toolkit does it too.</summary>
    public void Dispose()
    {
        _isDisposed = true;
        _value.Dispose();
    }

    private string MakeText() => _isDisposed ? "" : _value.Span.ToString();
}
