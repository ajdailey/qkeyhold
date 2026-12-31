using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace QKeyhold.Ui.Secrets;

/// <summary>
/// Which emoji need a selector or join, from <c>emoji-test.txt</c> of Unicode 18. A newer emoji
/// that is missing here only makes the notice about characters the user cannot see appear.
/// </summary>
internal static class SecretEmoji
{
    /// <summary>Shown as text without a selector.</summary>
    private static readonly FrozenSet<int> _textByDefault = Parse(
        "A9 AE 203C 2049 2122 2139 2194-2199 21A9-21AA 2328 23CF 23ED-23EF 23F1-23F2 "
            + "23F8-23FA 24C2 25AA-25AB 25B6 25C0 25FB-25FC 2600-2604 260E 2611 2618 261D "
            + "2620 2622-2623 2626 262A 262E-262F 2638-263A 2640 2642 265F-2660 2663 "
            + "2665-2666 2668 267B 267E 2692 2694-2697 2699 269B-269C 26A0 26A7 26B0-26B1 "
            + "26C8 26CF 26D1 26D3 26E9 26F0-26F1 26F4 26F7-26F9 2702 2708-2709 270C-270D "
            + "270F 2712 2714 2716 271D 2721 2733-2734 2744 2747 2763-2764 27A1 2934-2935 "
            + "2B05-2B07 3030 303D 3297 3299 1F170-1F171 1F17E-1F17F 1F202 1F237 1F321 "
            + "1F324-1F32C 1F336 1F37D 1F396-1F397 1F399-1F39B 1F39E-1F39F 1F3CB-1F3CE "
            + "1F3D4-1F3DF 1F3F3 1F3F5 1F3F7 1F43F 1F441 1F4FD 1F549-1F54A 1F56F-1F570 "
            + "1F573-1F579 1F587 1F58A-1F58D 1F590 1F5A5 1F5A8 1F5B1-1F5B2 1F5BC 1F5C2-1F5C4 "
            + "1F5D1-1F5D3 1F5DC-1F5DE 1F5E1 1F5E3 1F5E8 1F5EF 1F5F3 1F5FA 1F6CB 1F6CD-1F6CF "
            + "1F6E0-1F6E5 1F6E9 1F6F0 1F6F3"
    );

    /// <summary>Before a joiner.</summary>
    private static readonly FrozenSet<int> _before = Parse(
        "2640 2642 26D3 26F9 2764 1F344 1F34B 1F3C3-1F3C4 1F3CA-1F3CC 1F3F3-1F3F4 "
            + "1F3FB-1F3FF 1F408 1F415 1F426 1F430 1F43B 1F441 1F466-1F469 1F46E-1F471 1F473 "
            + "1F477 1F481-1F482 1F486-1F487 1F48B 1F575 1F62E 1F635-1F636 1F642 1F645-1F647 "
            + "1F64B 1F64D-1F64E 1F6A3 1F6B4-1F6B6 1F91D 1F926 1F935 1F937-1F939 1F93C-1F93E "
            + "1F9AF 1F9B8-1F9B9 1F9BC-1F9BD 1F9CD-1F9CF 1F9D1-1F9D2 1F9D4 1F9D6-1F9DF 1FAEF"
    );

    /// <summary>After a joiner.</summary>
    private static readonly FrozenSet<int> _after = Parse(
        "2194-2195 2620 2640 2642 2695-2696 26A7 2708 2744 2764 27A1 2B1B 1F308 1F32B "
            + "1F33E 1F373 1F37C 1F384 1F393 1F3A4 1F3A8 1F3EB 1F3ED 1F430 1F466-1F469 1F48B "
            + "1F4A5 1F4A8 1F4AB 1F4BB-1F4BC 1F525 1F527 1F52C 1F5E8 1F680 1F692 1F7E9 1F7EB "
            + "1F91D 1F9AF-1F9B3 1F9BA 1F9BC-1F9BD 1F9D1-1F9D2 1FA70 1FA79 1FAEF 1FAF2"
    );

    /// <summary>True when a selector makes a picture of a character.</summary>
    /// <param name="rune">The character.</param>
    internal static bool IsTextByDefault(Rune rune) => _textByDefault.Contains(rune.Value);

    /// <summary>True when a joiner between two emoji can make one picture of them.</summary>
    /// <param name="before">The first.</param>
    /// <param name="after">The text that starts with the second.</param>
    internal static bool Joins(Rune before, ReadOnlySpan<char> after)
    {
        _ = Rune.DecodeFromUtf16(after, out var next, out _);
        return _before.Contains(before.Value) && _after.Contains(next.Value);
    }

    private static FrozenSet<int> Parse(string ranges)
    {
        var all = new HashSet<int>();
        foreach (var range in ranges.Split(' '))
        {
            var ends = range.Split('-');
            var last = Hex(ends[^1]);
            for (var each = Hex(ends[0]); each <= last; each++)
            {
                all.Add(each);
            }
        }
        return all.ToFrozenSet();

        static int Hex(string number) =>
            int.Parse(number, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }
}
