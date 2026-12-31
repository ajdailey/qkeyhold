using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Xml;

/// <summary>Reads the document into the model. <c>EntryReader</c> reads groups and entries.</summary>
/// <param name="cursor">The document.</param>
/// <param name="headerHash">KDBX 3.1: the SHA-256 the document must hold. Null in KDBX 4.</param>
/// <param name="attachments">
/// The contents by number. KDBX 3.1 has them in the document, and they are added here.
/// </param>
internal sealed class DocumentReader(
    XmlCursor cursor,
    byte[]? headerHash,
    Dictionary<int, SecretValue> attachments
)
{
    /// <summary>Reads the whole document.</summary>
    /// <param name="file">Receives unknown children of the root element.</param>
    internal (KdbxMeta Meta, KdbxRoot Root) Read(KdbxNode file)
    {
        var entries = new EntryReader(cursor);
        KdbxMeta? meta = null;
        KdbxRoot? root = null;
        cursor.MoveToRoot("KeePassFile");
        var children = cursor.Enter(file);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "Meta" when meta is null:
                    meta = ReadMeta();
                    break;
                case "Root" when root is null:
                    root = ReadRoot(entries);
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        cursor.MoveToEnd();
        if (meta is null || root is null)
        {
            throw new KdbxException(DatabaseError.InvalidContent);
        }
        entries.Resolve(attachments);
        return (meta, root);
    }

    private KdbxMeta ReadMeta()
    {
        var meta = new KdbxMeta();
        var hasHash = false;
        var hasAttachments = headerHash is null;
        var children = cursor.Enter(meta);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "Generator" when meta.Generator is null:
                    meta.Generator = cursor.ReadString();
                    break;
                case "HeaderHash" when !hasHash:
                    CheckHeader(cursor.ReadForm());
                    hasHash = true;
                    break;
                case "Binaries" when !hasAttachments:
                    ReadAttachments(meta);
                    hasAttachments = true;
                    break;
                case "MemoryProtection" when meta.MemoryProtection is null:
                    meta.MemoryProtection = ReadMemoryProtection();
                    break;
                case "CustomIcons" when meta.CustomIcons is null:
                    meta.CustomIcons = ReadList("Icon", ReadIcon);
                    break;
                case "CustomData" when meta.CustomData is null:
                    meta.CustomData = CustomDataReader.Read(cursor);
                    break;
                default:
                    ReadSetting(meta, children);
                    break;
            }
        }
        if (headerHash is not null && !hasHash)
        {
            // Without it a changed key of the protected values would show wrong ones.
            throw new KdbxException(DatabaseError.InvalidContent);
        }
        return meta;
    }

    private static void ReadSetting(KdbxMeta meta, XmlChildren children)
    {
        switch (children.Name)
        {
            case "SettingsChanged" when meta.SettingsChanged is null:
                meta.SettingsChanged = children.Value(ValueText.Time);
                break;
            case "DatabaseName" when meta.DatabaseName is null:
                meta.DatabaseName = children.Text();
                break;
            case "DatabaseNameChanged" when meta.DatabaseNameChanged is null:
                meta.DatabaseNameChanged = children.Value(ValueText.Time);
                break;
            case "DatabaseDescription" when meta.DatabaseDescription is null:
                meta.DatabaseDescription = children.Text();
                break;
            case "DatabaseDescriptionChanged" when meta.DatabaseDescriptionChanged is null:
                meta.DatabaseDescriptionChanged = children.Value(ValueText.Time);
                break;
            case "DefaultUserName" when meta.DefaultUserName is null:
                meta.DefaultUserName = children.Text();
                break;
            case "DefaultUserNameChanged" when meta.DefaultUserNameChanged is null:
                meta.DefaultUserNameChanged = children.Value(ValueText.Time);
                break;
            case "MaintenanceHistoryDays" when meta.MaintenanceHistoryDays is null:
                meta.MaintenanceHistoryDays = children.Value(ValueText.UInt32);
                break;
            case "Color" when meta.Color is null:
                meta.Color = children.Text();
                break;
            case "MasterKeyChanged" when meta.MasterKeyChanged is null:
                meta.MasterKeyChanged = children.Value(ValueText.Time, canBeEmpty: true);
                break;
            case "MasterKeyChangeRec" when meta.MasterKeyChangeRec is null:
                meta.MasterKeyChangeRec = children.Value(ValueText.Int64);
                break;
            case "MasterKeyChangeForce" when meta.MasterKeyChangeForce is null:
                meta.MasterKeyChangeForce = children.Value(ValueText.Int64);
                break;
            case "MasterKeyChangeForceOnce" when meta.MasterKeyChangeForceOnce is null:
                meta.MasterKeyChangeForceOnce = children.Value(ValueText.Boolean);
                break;
            case "RecycleBinEnabled" when meta.RecycleBinEnabled is null:
                meta.RecycleBinEnabled = children.Value(ValueText.Boolean);
                break;
            case "RecycleBinUUID" when meta.RecycleBin is null:
                meta.RecycleBin = children.Value(ValueText.Id);
                break;
            case "RecycleBinChanged" when meta.RecycleBinChanged is null:
                meta.RecycleBinChanged = children.Value(ValueText.Time);
                break;
            case "EntryTemplatesGroup" when meta.EntryTemplatesGroup is null:
                meta.EntryTemplatesGroup = children.Value(ValueText.Id);
                break;
            case "EntryTemplatesGroupChanged" when meta.EntryTemplatesGroupChanged is null:
                meta.EntryTemplatesGroupChanged = children.Value(ValueText.Time);
                break;
            case "HistoryMaxItems" when meta.HistoryMaxItems is null:
                meta.HistoryMaxItems = children.Value(ValueText.Int32);
                break;
            case "HistoryMaxSize" when meta.HistoryMaxSize is null:
                meta.HistoryMaxSize = children.Value(ValueText.Int64);
                break;
            case "LastSelectedGroup" when meta.LastSelectedGroup is null:
                meta.LastSelectedGroup = children.Value(ValueText.Id);
                break;
            case "LastTopVisibleGroup" when meta.LastTopVisibleGroup is null:
                meta.LastTopVisibleGroup = children.Value(ValueText.Id);
                break;
            default:
                children.Unknown();
                break;
        }
    }

    /// <summary>
    /// Checks the hash of KDBX 3.1. That of KDBX 4 is not compared: the HMAC has proven the header,
    /// and a refusal would only lock the user out.
    /// </summary>
    private void CheckHeader(string text)
    {
        if (headerHash is null)
        {
            return;
        }
        Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes + 1];
        if (
            !Convert.TryFromBase64String(text, expected, out var count)
            || !CryptographicOperations.FixedTimeEquals(expected[..count], headerHash)
        )
        {
            throw new KdbxException(DatabaseError.DamagedHeader);
        }
    }

    /// <summary>Reads the attachments of KDBX 3.1; unknown children go to the settings.</summary>
    private void ReadAttachments(KdbxMeta meta)
    {
        var children = cursor.Enter(meta);
        while (children.Next())
        {
            if (
                children.Name == "Binary"
                && cursor.NumberAttribute("ID") is { } id
                && !attachments.ContainsKey(id)
            )
            {
                cursor.Retain(ModelSize.AttachmentPlace);
                attachments.Add(id, cursor.ReadAttachment("ID"));
                cursor.CheckObjects(attachments.Count);
            }
            else
            {
                // The list is not written, so its children lose their place.
                cursor.Note(ReadOnlyReason.UnknownContent);
                children.Unknown();
            }
        }
    }

    private KdbxMemoryProtection ReadMemoryProtection()
    {
        var protection = new KdbxMemoryProtection();
        var children = cursor.Enter(protection);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "ProtectTitle" when protection.Title is null:
                    protection.Title = children.Value(ValueText.Boolean);
                    break;
                case "ProtectUserName" when protection.UserName is null:
                    protection.UserName = children.Value(ValueText.Boolean);
                    break;
                case "ProtectPassword" when protection.Password is null:
                    protection.Password = children.Value(ValueText.Boolean);
                    break;
                case "ProtectURL" when protection.Url is null:
                    protection.Url = children.Value(ValueText.Boolean);
                    break;
                case "ProtectNotes" when protection.Notes is null:
                    protection.Notes = children.Value(ValueText.Boolean);
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        return protection;
    }

    private KdbxIcon ReadIcon()
    {
        var icon = new KdbxIcon();
        var children = cursor.Enter(icon);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "UUID" when icon.Id is null:
                    icon.Id = children.Value(ValueText.Id);
                    break;
                case "Data" when icon.Data is null:
                    icon.Data = cursor.ReadBytes();
                    break;
                case "Name" when icon.Name is null:
                    icon.Name = cursor.ReadString();
                    break;
                case "LastModificationTime" when icon.LastModificationTime is null:
                    icon.LastModificationTime = children.Value(ValueText.Time);
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        return icon;
    }

    private KdbxRoot ReadRoot(EntryReader entries)
    {
        KdbxGroup? group = null;
        KdbxList<KdbxDeletedObject>? deleted = null;
        var unknown = new KdbxList<UnknownElement>();
        var children = cursor.Enter(unknown);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "Group" when group is null:
                    group = entries.ReadGroup();
                    break;
                case "DeletedObjects" when deleted is null:
                    deleted = ReadList("DeletedObject", ReadDeletedObject);
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        var root = new KdbxRoot
        {
            Group = group ?? throw new KdbxException(DatabaseError.InvalidContent),
            DeletedObjects = deleted,
        };
        foreach (var element in unknown.UnknownElements)
        {
            root.AddUnknown(element);
        }
        return root;
    }

    private KdbxDeletedObject ReadDeletedObject()
    {
        var deleted = new KdbxDeletedObject();
        var children = cursor.Enter(deleted);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "UUID" when deleted.Id is null:
                    deleted.Id = children.Value(ValueText.Id);
                    break;
                case "DeletionTime" when deleted.DeletionTime is null:
                    deleted.DeletionTime = children.Value(ValueText.Time);
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        return deleted;
    }

    private KdbxList<T> ReadList<T>(string name, Func<T> read)
    {
        var list = new KdbxList<T>();
        var children = cursor.Enter(list);
        while (children.Next())
        {
            if (children.Name == name)
            {
                list.ItemList.Add(read());
                cursor.CheckObjects(list.Items.Count);
            }
            else
            {
                children.Unknown();
            }
        }
        return list;
    }
}
