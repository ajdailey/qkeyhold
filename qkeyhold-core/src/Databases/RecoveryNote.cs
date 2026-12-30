using System.Buffers.Text;
using System.Globalization;
using System.Text;
using QKeyhold.Core.Storage;

namespace QKeyhold.Core.Databases;

/// <summary>What a session writes into a recovery file, inside of the encryption.</summary>
/// <param name="Written">When, in UTC.</param>
/// <param name="Place">
/// The database and its version, or null when this store cannot read them. Nothing has looked at the place.
/// </param>
internal sealed record RecoveryNote(
    DateTime Written,
    (DatabaseReference Database, DatabaseStamp Stamp)? Place
)
{
    /// <summary>Makes the text.</summary>
    /// <param name="store">Describes the place.</param>
    /// <param name="database">The place of the session.</param>
    /// <param name="stamp">The version the edits are based on.</param>
    /// <param name="now">The time.</param>
    internal static byte[] Text(
        IDatabaseStore store,
        DatabaseReference database,
        DatabaseStamp stamp,
        DateTimeOffset now
    ) =>
        [
            .. Encoding.UTF8.GetBytes(
                string.Create(CultureInfo.InvariantCulture, $"{now.UtcTicks}\n")
            ),
            .. store.Describe(database, stamp),
        ];

    /// <summary>Takes it out of a database, which then has the content of the session it came from.</summary>
    /// <param name="store">Reads the place.</param>
    /// <param name="database">The database.</param>
    /// <param name="state">The session whose end clears the text, or null.</param>
    /// <returns>Null when it has none of this form.</returns>
    /// <exception cref="ObjectDisposedException">That session was disposed.</exception>
    internal static RecoveryNote? Take(
        IDatabaseStore store,
        IOpenDatabase database,
        SessionState? state = null
    )
    {
        using var text = database.TakeNote();
        if (text is null)
        {
            return null;
        }
        using var held = state?.Hold(text);
        if (
            !Utf8Parser.TryParse(text.Span, out long ticks, out var length)
            || ticks < 0
            || ticks > DateTime.MaxValue.Ticks
            || length >= text.Length
        )
        {
            return null;
        }
        return new RecoveryNote(
            new DateTime(ticks, DateTimeKind.Utc),
            store.Recall(text.Span[(length + 1)..])
        );
    }
}
