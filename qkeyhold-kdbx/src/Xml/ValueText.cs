using System.Buffers.Binary;
using System.Globalization;

namespace QKeyhold.Kdbx.Xml;

/// <summary>
/// Reads the values of the document that are no free text. Each method returns null for a text that
/// is not in the form of the published schema.
/// </summary>
internal static class ValueText
{
    private const string Iso = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK";

    /// <summary>Reads a truth value. KeePass writes small letters in some places.</summary>
    internal static bool? Boolean(string text) =>
        text.Equals("True", StringComparison.OrdinalIgnoreCase) ? true
        : text.Equals("False", StringComparison.OrdinalIgnoreCase) ? false
        : null;

    /// <summary>Reads a truth value that can be left to the parent group.</summary>
    internal static Model.KdbxInherited? Inherited(string text) =>
        text.Equals("null", StringComparison.OrdinalIgnoreCase)
            ? Model.KdbxInherited.Inherit
            : Boolean(text) switch
            {
                true => Model.KdbxInherited.Yes,
                false => Model.KdbxInherited.No,
                null => null,
            };

    internal static int? Int32(string text) => Number<int>(text);

    internal static long? Int64(string text) => Number<long>(text);

    internal static uint? UInt32(string text) => Number<uint>(text);

    internal static ulong? UInt64(string text) => Number<ulong>(text);

    /// <summary>Reads a UUID: 16 bytes in Base64.</summary>
    internal static Guid? Id(string text)
    {
        Span<byte> bytes = stackalloc byte[18];
        return Convert.TryFromBase64String(text, bytes, out var count) && count == 16
            ? new Guid(bytes[..16], bigEndian: true)
            : null;
    }

    /// <summary>
    /// Reads a time: seconds since the year 1 as 8 bytes in Base64, or ISO 8601. A time without a
    /// zone is taken as UTC. Both forms are read in every version.
    /// </summary>
    internal static DateTime? Time(string text)
    {
        Span<byte> bytes = stackalloc byte[9];
        if (Convert.TryFromBase64String(text, bytes, out var count) && count == sizeof(long))
        {
            var seconds = BinaryPrimitives.ReadInt64LittleEndian(bytes);
            return seconds >= 0 && seconds <= DateTime.MaxValue.Ticks / TimeSpan.TicksPerSecond
                ? new DateTime(seconds * TimeSpan.TicksPerSecond, DateTimeKind.Utc)
                : null;
        }
        return DateTime.TryParseExact(
            text,
            Iso,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var time
        )
            ? time
            : null;
    }

    private static T? Number<T>(string text)
        where T : struct, System.Numerics.INumber<T> =>
        T.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
