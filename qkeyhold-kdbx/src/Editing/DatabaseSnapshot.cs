using QKeyhold.Core.Security;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>
/// Copies a whole database for a recovery file. The copy has every object of its own and shares the
/// values, which never change, so that it can be written while the original is edited.
/// </summary>
/// <remarks>
/// The note of the caller is one item in the custom data of the database, inside the encryption. It has a
/// time, which makes the file KDBX 4.1. Three digits stand before the text of the caller: whether the
/// database had custom data, and its version, which a save of the recovered database must not change.
/// </remarks>
internal static class DatabaseSnapshot
{
    /// <summary>The name of the item.</summary>
    internal const string NoteKey = "QKeyhold.Recovery";

    private const int _digits = 3;

    /// <summary>Copies a database that no edit changes meanwhile.</summary>
    /// <param name="from">The database.</param>
    /// <param name="pool">Holds its values.</param>
    /// <param name="note">What to store with it, as UTF-8 text.</param>
    /// <param name="now">The time of the note.</param>
    internal static KdbxDatabase Of(
        KdbxDatabase from,
        SecretPool pool,
        ReadOnlySpan<byte> note,
        DateTimeOffset now
    )
    {
#pragma warning disable CA2000 // The database disposes it.
        var own = new SecretPool(new Budget(new KdbxLimits(), CancellationToken.None));
#pragma warning restore CA2000
        var copy = Of(from, pool, own);
        var (meta, header) = (copy.Meta, from.Header);
        using (var text = new SecretBuffer())
        {
            var digits = text.GetSpan(_digits);
            digits[0] = Digit(from.Meta.CustomData is null ? 0 : 1);
            digits[1] = Digit(header.Major);
            digits[2] = Digit(header.Minor);
            text.Advance(_digits);
            note.CopyTo(text.GetSpan(note.Length + 1));
            text.Advance(note.Length);
            var items = (meta.CustomData ??= new()).ItemList;
            // One of an earlier recovery that another program left in the database.
            items.RemoveAll(IsNote);
            items.Add(
                new KdbxCustomData
                {
                    Key = NoteKey,
                    Value = own.Take(text, isProtected: false),
                    LastModificationTime = Clock.Seconds(now),
                }
            );
        }
        return copy;
    }

    /// <summary>Copies a database that no edit changes meanwhile, without a note.</summary>
    /// <param name="from">The database.</param>
    /// <param name="pool">Holds its values.</param>
    /// <param name="own">Holds what the copy adds; its dispose clears that only.</param>
    internal static KdbxDatabase Of(KdbxDatabase from, SecretPool pool, SecretPool own)
    {
        var root = new KdbxRoot
        {
            Group = Group(from.Root.Group),
            DeletedObjects = ModelCopy.Copy(from.Root.DeletedObjects, each => new KdbxDeletedObject
            {
                Id = each.Id,
                DeletionTime = each.DeletionTime,
            }),
        };
        root.ShareUnknown(from.Root);
        var copy = new KdbxDatabase(pool, own, from.Revision)
        {
            FileHeader = from.FileHeader,
            InnerCipher = from.InnerCipher,
            UnknownInnerFields = from.UnknownInnerFields,
            Attachments = from.Attachments,
            ReadOnlyReasons = from.ReadOnlyReasons,
            Meta = Meta(from.Meta),
            Root = root,
        };
        copy.ShareUnknown(from);
        copy.MarkSaved(from.Header);
        return copy;
    }

    /// <summary>Takes the note out of a database, which then is as it was when it was copied.</summary>
    /// <param name="database">A database that was opened.</param>
    /// <returns>The text of the caller, which disposes it, or null when there is no note.</returns>
    internal static SecretBytes? Take(KdbxDatabase database)
    {
        if (
            database.Meta.CustomData is not { } data
            || data.ItemList.FindLast(IsNote) is not { Value: { Length: >= _digits } value } item
        )
        {
            return null;
        }
        var (hadData, major, minor) = value.Read(static bytes => (bytes[0], bytes[1], bytes[2]));
        if (
            (hadData, major, minor)
            is not
            ((byte)'0' or (byte)'1', (byte)'3' or (byte)'4', <= (byte)'9')
        )
        {
            return null;
        }
        data.ItemList.Remove(item);
        // Another program can have added items since.
        if (hadData == '0' && data.ItemList.Count == 0)
        {
            database.Meta.CustomData = null;
        }
        database.MarkSaved(database.Header with { Major = major - '0', Minor = minor - '0' });
        return value.Read(static bytes => new SecretBytes(bytes[_digits..]));
    }

    private static bool IsNote(KdbxCustomData item) => item.Key == NoteKey;

    private static byte Digit(int number) => checked((byte)('0' + number));

    /// <summary>Copies the settings and shared data.</summary>
    internal static KdbxMeta Meta(KdbxMeta from)
    {
        var to = new KdbxMeta
        {
            Generator = from.Generator,
            SettingsChanged = from.SettingsChanged,
            DatabaseNameChanged = from.DatabaseNameChanged,
            DatabaseDescriptionChanged = from.DatabaseDescriptionChanged,
            DefaultUserName = from.DefaultUserName,
            DefaultUserNameChanged = from.DefaultUserNameChanged,
            MaintenanceHistoryDays = from.MaintenanceHistoryDays,
            Color = from.Color,
            MasterKeyChanged = from.MasterKeyChanged,
            MasterKeyChangeRec = from.MasterKeyChangeRec,
            MasterKeyChangeForce = from.MasterKeyChangeForce,
            MasterKeyChangeForceOnce = from.MasterKeyChangeForceOnce,
            RecycleBinEnabled = from.RecycleBinEnabled,
            RecycleBin = from.RecycleBin,
            RecycleBinChanged = from.RecycleBinChanged,
            EntryTemplatesGroup = from.EntryTemplatesGroup,
            EntryTemplatesGroupChanged = from.EntryTemplatesGroupChanged,
            HistoryMaxItems = from.HistoryMaxItems,
            HistoryMaxSize = from.HistoryMaxSize,
            LastSelectedGroup = from.LastSelectedGroup,
            LastTopVisibleGroup = from.LastTopVisibleGroup,
        };
        // Name, description, custom data and icons.
        ModelCopy.Copy(from, to);
        if (from.MemoryProtection is { } protection)
        {
            to.MemoryProtection = new KdbxMemoryProtection
            {
                Title = protection.Title,
                UserName = protection.UserName,
                Password = protection.Password,
                Url = protection.Url,
                Notes = protection.Notes,
            };
            to.MemoryProtection.ShareUnknown(protection);
        }
        to.ShareUnknown(from);
        return to;
    }

    /// <summary>As deep as the reader allows.</summary>
    private static KdbxGroup Group(KdbxGroup from)
    {
        var to = new KdbxGroup();
        ModelCopy.Copy(from, to);
        to.EntryList.AddRange(from.EntryList.Select(Entry));
        to.GroupList.AddRange(from.GroupList.Select(Group));
        return to;
    }

    /// <summary>Copies an entry with its history.</summary>
    internal static KdbxEntry Entry(KdbxEntry from)
    {
        var to = new KdbxEntry();
        ModelCopy.Copy(from, to);
        to.History = ModelCopy.Copy(from.History, Entry);
        return to;
    }
}
