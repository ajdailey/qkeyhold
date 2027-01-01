using System.Globalization;
using System.Text;

namespace QKeyhold.App.Config;

/// <summary>
/// Writes any text as the value of one line in the settings file: <c>%</c>, control characters and blanks at
/// an end become <c>%</c> with four hexadecimal digits. A file name can hold a line end on Linux and macOS.
/// </summary>
internal static class SettingsText
{
    /// <summary>Returns the value for a text.</summary>
    /// <param name="text">The text.</param>
    internal static string Write(string text)
    {
        var value = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var isEnd = i == 0 || i == text.Length - 1;
            // Half a pair of surrogates would not come back from UTF-8.
            if (
                text[i] == '%'
                || char.IsControl(text[i])
                || (isEnd && char.IsWhiteSpace(text[i]))
                || (char.IsSurrogate(text[i]) && !IsPaired(text, i))
            )
            {
                value.Append(CultureInfo.InvariantCulture, $"%{(int)text[i]:X4}");
            }
            else
            {
                value.Append(text[i]);
            }
        }
        return value.ToString();
    }

    /// <summary>Returns the text of a value, or null when no text is written that way.</summary>
    /// <param name="value">The value.</param>
    internal static string? Read(string value)
    {
        var text = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '%')
            {
                text.Append(value[i]);
                continue;
            }
            if (
                i + 4 >= value.Length
                || !ushort.TryParse(
                    value.AsSpan(i + 1, 4),
                    NumberStyles.AllowHexSpecifier,
                    CultureInfo.InvariantCulture,
                    out var code
                )
            )
            {
                return null;
            }
            text.Append((char)code);
            i += 4;
        }
        return text.ToString();
    }

    private static bool IsPaired(string text, int at) =>
        (at + 1 < text.Length && char.IsSurrogatePair(text[at], text[at + 1]))
        || (at > 0 && char.IsSurrogatePair(text[at - 1], text[at]));
}
