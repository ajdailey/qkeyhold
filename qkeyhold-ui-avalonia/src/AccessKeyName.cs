using Avalonia.Data.Converters;
using QKeyhold.App.I18n;

namespace QKeyhold.Ui;

/// <summary>Makes the name a screen reader says from a label with an access key.</summary>
/// <remarks>Public, as the toolkit's markup finds no internal member.</remarks>
public static class AccessKeyName
{
    /// <summary>Text without its marks; null for other content, which the toolkit names.</summary>
    public static readonly IValueConverter OfContent = new FuncValueConverter<object?, string?>(
        content => content is string label ? Mnemonics.Plain(label) : null
    );
}
