using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Xml;

/// <summary>Writes the model as the document of KDBX 4, in the order of the published schema.</summary>
/// <param name="output">The document.</param>
/// <param name="attachments">The number of each content in the inner header.</param>
internal sealed class DocumentWriter(
    XmlOutput output,
    IReadOnlyDictionary<SecretValue, int> attachments
)
{
    /// <summary>The name of this program in the file.</summary>
    private const string Generator = "QKeyhold";

    private int _groups;
    private int _entries;
    private int _attachments;

    /// <summary>Writes the whole document.</summary>
    internal void Write(KdbxDatabase database)
    {
        output.WriteDeclaration();
        var file = output.Enter("KeePassFile"u8, database);
        file.Next();
        Write(database.Meta);
        file.Next();
        var root = output.Enter("Root"u8, database.Root);
        root.Next();
        Write(database.Root.Group);
        WriteList(root, "DeletedObjects"u8, database.Root.DeletedObjects, (parent, deleted) =>
        {
            parent.Next();
            var children = output.Enter("DeletedObject"u8, deleted);
            children.Id("UUID"u8, deleted.Id);
            children.Time("DeletionTime"u8, deleted.DeletionTime);
            children.End("DeletedObject"u8);
        });
        root.End("Root"u8);
        file.End("KeePassFile"u8);
    }

    private void Write(KdbxMeta meta)
    {
        var children = output.Enter("Meta"u8, meta);
        children.Text("Generator"u8, Generator);
        children.Time("SettingsChanged"u8, meta.SettingsChanged);
        children.Text("DatabaseName"u8, meta.DatabaseName);
        children.Time("DatabaseNameChanged"u8, meta.DatabaseNameChanged);
        children.Text("DatabaseDescription"u8, meta.DatabaseDescription);
        children.Time("DatabaseDescriptionChanged"u8, meta.DatabaseDescriptionChanged);
        children.Text("DefaultUserName"u8, meta.DefaultUserName);
        children.Time("DefaultUserNameChanged"u8, meta.DefaultUserNameChanged);
        children.Number("MaintenanceHistoryDays"u8, meta.MaintenanceHistoryDays);
        children.Text("Color"u8, meta.Color);
        children.Time("MasterKeyChanged"u8, meta.MasterKeyChanged);
        children.Number("MasterKeyChangeRec"u8, meta.MasterKeyChangeRec);
        children.Number("MasterKeyChangeForce"u8, meta.MasterKeyChangeForce);
        children.Boolean("MasterKeyChangeForceOnce"u8, meta.MasterKeyChangeForceOnce);
        if (meta.MemoryProtection is { } protection)
        {
            children.Next();
            Write(protection);
        }
        WriteList(children, "CustomIcons"u8, meta.CustomIcons, Write);
        children.Boolean("RecycleBinEnabled"u8, meta.RecycleBinEnabled);
        children.Id("RecycleBinUUID"u8, meta.RecycleBin);
        children.Time("RecycleBinChanged"u8, meta.RecycleBinChanged);
        children.Id("EntryTemplatesGroup"u8, meta.EntryTemplatesGroup);
        children.Time("EntryTemplatesGroupChanged"u8, meta.EntryTemplatesGroupChanged);
        children.Number("HistoryMaxItems"u8, meta.HistoryMaxItems);
        children.Number("HistoryMaxSize"u8, meta.HistoryMaxSize);
        children.Id("LastSelectedGroup"u8, meta.LastSelectedGroup);
        children.Id("LastTopVisibleGroup"u8, meta.LastTopVisibleGroup);
        WriteList(children, "CustomData"u8, meta.CustomData, Write);
        children.End("Meta"u8);
    }

    private void Write(KdbxMemoryProtection protection)
    {
        var children = output.Enter("MemoryProtection"u8, protection);
        children.Boolean("ProtectTitle"u8, protection.Title);
        children.Boolean("ProtectUserName"u8, protection.UserName);
        children.Boolean("ProtectPassword"u8, protection.Password);
        children.Boolean("ProtectURL"u8, protection.Url);
        children.Boolean("ProtectNotes"u8, protection.Notes);
        children.End("MemoryProtection"u8);
    }

    private void Write(XmlOutputChildren parent, KdbxIcon icon)
    {
        parent.Next();
        var children = output.Enter("Icon"u8, icon);
        children.Id("UUID"u8, icon.Id);
        children.Bytes("Data"u8, icon.Data);
        children.Text("Name"u8, icon.Name);
        children.Time("LastModificationTime"u8, icon.LastModificationTime);
        children.End("Icon"u8);
    }

    private void Write(XmlOutputChildren parent, KdbxCustomData item)
    {
        parent.Next();
        var children = output.Enter("Item"u8, item);
        children.Text("Key"u8, item.Key);
        children.Value("Value"u8, item.Value);
        children.Time("LastModificationTime"u8, item.LastModificationTime);
        children.End("Item"u8);
    }

    private void Write(KdbxGroup group)
    {
        _groups++;
        output.CheckObjects(_groups);
        var children = output.Enter("Group"u8, group);
        children.Id("UUID"u8, group.Id);
        children.Text("Name"u8, group.Name);
        children.Text("Notes"u8, group.Notes);
        children.Number("IconID"u8, group.Icon);
        children.Id("CustomIconUUID"u8, group.CustomIcon);
        Write(children, group.Times);
        children.Boolean("IsExpanded"u8, group.IsExpanded);
        children.Text("DefaultAutoTypeSequence"u8, group.DefaultAutoTypeSequence);
        children.Inherited("EnableAutoType"u8, group.EnableAutoType);
        children.Inherited("EnableSearching"u8, group.EnableSearching);
        children.Id("LastTopVisibleEntry"u8, group.LastTopVisibleEntry);
        children.Id("PreviousParentGroup"u8, group.PreviousParentGroup);
        children.Text("Tags"u8, group.Tags);
        WriteList(children, "CustomData"u8, group.CustomData, Write);
        foreach (var entry in group.EntryList)
        {
            Write(children, entry);
        }
        foreach (var each in group.GroupList)
        {
            children.Next();
            Write(each);
        }
        children.End("Group"u8);
    }

    private void Write(XmlOutputChildren parent, KdbxTimes? times)
    {
        if (times is null)
        {
            return;
        }
        parent.Next();
        var children = output.Enter("Times"u8, times);
        children.Time("CreationTime"u8, times.Created);
        children.Time("LastModificationTime"u8, times.Modified);
        children.Time("LastAccessTime"u8, times.Accessed);
        children.Time("ExpiryTime"u8, times.Expiry);
        children.Boolean("Expires"u8, times.Expires);
        children.Number("UsageCount"u8, times.UsageCount);
        children.Time("LocationChanged"u8, times.LocationChanged);
        children.End("Times"u8);
    }

    private void Write(XmlOutputChildren parent, KdbxEntry entry)
    {
        _entries++;
        output.CheckObjects(_entries);
        parent.Next();
        var children = output.Enter("Entry"u8, entry);
        children.Id("UUID"u8, entry.Id);
        children.Number("IconID"u8, entry.Icon);
        children.Id("CustomIconUUID"u8, entry.CustomIcon);
        children.Text("ForegroundColor"u8, entry.ForegroundColor);
        children.Text("BackgroundColor"u8, entry.BackgroundColor);
        children.Text("OverrideURL"u8, entry.OverrideUrl);
        children.Boolean("QualityCheck"u8, entry.QualityCheck);
        children.Text("Tags"u8, entry.Tags);
        children.Id("PreviousParentGroup"u8, entry.PreviousParentGroup);
        Write(children, entry.Times);
        foreach (var field in entry.FieldList)
        {
            children.Next();
            var parts = output.Enter("String"u8, field);
            parts.Text("Key"u8, field.Key);
            parts.Value("Value"u8, field.Value);
            parts.End("String"u8);
        }
        foreach (var attachment in entry.AttachmentList)
        {
            Write(children, attachment);
        }
        Write(children, entry.AutoType);
        WriteList(children, "CustomData"u8, entry.CustomData, Write);
        WriteList(children, "History"u8, entry.History, Write);
        children.End("Entry"u8);
    }

    private void Write(XmlOutputChildren parent, KdbxAttachment attachment)
    {
        _attachments++;
        output.CheckObjects(_attachments);
        parent.Next();
        var children = output.Enter("Binary"u8, attachment);
        children.Text("Key"u8, attachment.Name);
        if (attachment.Content is { } content)
        {
            children.Next().Reference(attachments[content]);
        }
        children.End("Binary"u8);
    }

    private void Write(XmlOutputChildren parent, KdbxAutoType? autoType)
    {
        if (autoType is null)
        {
            return;
        }
        parent.Next();
        var children = output.Enter("AutoType"u8, autoType);
        children.Boolean("Enabled"u8, autoType.Enabled);
        children.Number("DataTransferObfuscation"u8, autoType.Obfuscation);
        children.Text("DefaultSequence"u8, autoType.DefaultSequence);
        foreach (var window in autoType.WindowList)
        {
            children.Next();
            var parts = output.Enter("Association"u8, window);
            parts.Text("Window"u8, window.Window);
            parts.Text("KeystrokeSequence"u8, window.Sequence);
            parts.End("Association"u8);
        }
        children.End("AutoType"u8);
    }

    private void WriteList<T>(
        XmlOutputChildren parent,
        ReadOnlySpan<byte> name,
        KdbxList<T>? list,
        Action<XmlOutputChildren, T> write
    )
    {
        if (list is null)
        {
            return;
        }
        output.CheckObjects(list.ItemList.Count);
        parent.Next();
        var children = output.Enter(name, list);
        foreach (var item in list.ItemList)
        {
            write(children, item);
        }
        children.End(name);
    }
}
