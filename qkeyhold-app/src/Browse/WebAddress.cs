using System.Buffers;
using System.Globalization;
using System.Text;

namespace QKeyhold.App.Browse;

/// <summary>What an address is.</summary>
internal enum AddressKind
{
    /// <summary>No web address, and nothing in it looks like a name before a computer.</summary>
    Other,

    /// <summary>A web address with the computer a browser goes to.</summary>
    Computer,

    /// <summary>A web address whose computer a browser would change or refuse, or that is not written as usual.</summary>
    Unclear,

    /// <summary>No web address, but a name before an <c>@</c> and a computer.</summary>
    Login,

    /// <summary>The computer is missing, or stands behind what was read.</summary>
    Missing,
}

/// <summary>Finds the computer a browser would go to, by the rules browsers follow (WHATWG URL).</summary>
internal static class WebAddress
{
    private static readonly SearchValues<char> _ends = SearchValues.Create("/\\?#");

    /// <summary>What the name of a computer can have in ASCII.</summary>
    private static readonly SearchValues<char> _plain = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._"
    );

    private static readonly SearchValues<char> _plainNumbers = SearchValues.Create(
        "abcdefABCDEF0123456789:."
    );

    /// <summary>The digits of the highest port.</summary>
    private const int _longestPort = 5;

    /// <summary>
    /// Finds the computer of a web address, without the name and password that can stand before it: it stands
    /// behind the last <c>@</c> before the path.
    /// </summary>
    /// <param name="address">The address, or its start.</param>
    /// <param name="isWhole">Whether that is all of it.</param>
    /// <param name="host">
    /// The computer with its port as it is written. For <see cref="AddressKind.Login"/> what stands before the
    /// path, else the address.
    /// </param>
    internal static AddressKind Find(
        ReadOnlySpan<char> address,
        bool isWhole,
        out ReadOnlySpan<char> host
    )
    {
        host = address;
        var (start, isWeb, isUsual) = FindStart(address);
        var end = address[start..].IndexOfAny(_ends);
        if (end < 0 && !isWhole)
        {
            return AddressKind.Missing;
        }
        end = end < 0 ? address.Length : start + end;
        var place = address[start..end];
        var name = place.LastIndexOf('@');
        if (!isWeb)
        {
            if (name < 0)
            {
                return AddressKind.Other;
            }
            host = address[..end];
            return AddressKind.Login;
        }
        var found = place[(name + 1)..];
        if (found.IsWhiteSpace())
        {
            return name > 0 ? AddressKind.Missing : AddressKind.Other;
        }
        host = found;
        return isUsual && IsCertain(found) ? AddressKind.Computer : AddressKind.Unclear;
    }

    /// <summary>
    /// Shows a code in the place of each character outside ASCII, as in <c>b[U+0430]nk.example</c>. Other
    /// letters can look like those of a name the user knows.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <param name="length">The most characters to keep; <c>...</c> follows a cut.</param>
    /// <returns>Null when the computer is clear and has no such character.</returns>
    internal static string? Mark(ReadOnlySpan<char> address, int length) =>
        Find(address, isWhole: true, out var host) switch
        {
            AddressKind.Unclear => Codes(address, length),
            AddressKind.Computer when !Ascii.IsValid(host) => Codes(address, length),
            _ => null,
        };

    /// <summary>The same for a computer alone, of which the end stays.</summary>
    /// <param name="host">The computer.</param>
    /// <param name="isUnclear">Whether it has a mark in any case.</param>
    /// <param name="length">The most characters to keep; <c>...</c> stands before them after a cut.</param>
    internal static string? MarkHost(ReadOnlySpan<char> host, bool isUnclear, int length)
    {
        if (!isUnclear && Ascii.IsValid(host))
        {
            return null;
        }
        var start = Math.Max(0, host.Length - length);
        if (start > 0 && char.IsLowSurrogate(host[start]))
        {
            start++;
        }
        var codes = Codes(host[start..], int.MaxValue);
        return start == 0 && codes.Length <= length
            ? codes
            : $"...{codes.AsSpan(Math.Max(0, codes.Length - length))}";
    }

    private static string Codes(ReadOnlySpan<char> address, int length)
    {
        var marked = new StringBuilder();
        foreach (var rune in address.EnumerateRunes())
        {
            if (rune.Value is >= ' ' and <= '~')
            {
                marked.Append((char)rune.Value);
            }
            else
            {
                marked.Append(CultureInfo.InvariantCulture, $"[U+{rune.Value:X4}]");
            }
            if (marked.Length > length)
            {
                marked.Length = length;
                return marked.Append("...").ToString();
            }
        }
        return marked.ToString();
    }

    /// <summary>
    /// Finds what follows the scheme and every slash behind it. A browser takes a backslash for a slash, skips
    /// blanks at the start, and skips tabs and line ends everywhere.
    /// </summary>
    /// <returns>Its place, whether the scheme is that of a web address, and whether nothing was skipped.</returns>
    private static (int Start, bool IsWeb, bool IsUsual) FindStart(ReadOnlySpan<char> address)
    {
        var at = 0;
        while (at < address.Length && address[at] <= ' ')
        {
            at++;
        }
        var isUsual = at == 0;
        foreach (var scheme in (ReadOnlySpan<string>)["https:", "http:"])
        {
            var (next, matched) = (at, 0);
            for (; next < address.Length && matched < scheme.Length; next++)
            {
                if (address[next] is '\t' or '\r' or '\n')
                {
                    isUsual = false;
                }
                else if (char.ToLowerInvariant(address[next]) == scheme[matched])
                {
                    matched++;
                }
                else
                {
                    break;
                }
            }
            if (matched == scheme.Length)
            {
                var slashes = 0;
                for (; next < address.Length; next++)
                {
                    if (address[next] is '/' or '\\')
                    {
                        slashes++;
                    }
                    else if (address[next] is '\t' or '\r' or '\n')
                    {
                        isUsual = false;
                    }
                    else
                    {
                        break;
                    }
                }
                return (next, true, isUsual && slashes >= 2);
            }
        }
        // Another scheme, or none.
        var end = address.IndexOfAny(_ends);
        if (end < 0 || (end > 0 && address[end - 1] != ':'))
        {
            return (0, false, false);
        }
        var start = address[end..].IndexOfAnyExcept('/', '\\');
        return (start < 0 ? address.Length : end + start, false, false);
    }

    /// <summary>Whether a browser takes the name and the port as they are. Letters outside ASCII get codes.</summary>
    private static bool IsCertain(ReadOnlySpan<char> host)
    {
        var name = host;
        var port = host[..0];
        if (host[0] == '[')
        {
            var close = host.IndexOf(']');
            if (
                close < 0
                || host[1..close].ContainsAnyExcept(_plainNumbers)
                // A browser refuses what is no address.
                || Uri.CheckHostName(host[1..close].ToString()) != UriHostNameType.IPv6
            )
            {
                return false;
            }
            port = host[(close + 1)..];
            name = host[..0];
        }
        else if (host.IndexOf(':') is var colon and >= 0)
        {
            name = host[..colon];
            port = host[colon..];
        }
        if (name.IsEmpty && host[0] != '[')
        {
            return false;
        }
        foreach (var each in name)
        {
            if (char.IsAscii(each) && !_plain.Contains(each))
            {
                return false;
            }
        }
        return port.Length <= 1 + _longestPort
            && (port.IsEmpty || (port[0] == ':' && !port[1..].ContainsAnyExceptInRange('0', '9')));
    }
}
