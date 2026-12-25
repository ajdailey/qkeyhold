using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Xml;

/// <summary>Reads groups and entries and counts them.</summary>
/// <param name="cursor">The document.</param>
internal sealed class EntryReader(XmlCursor cursor)
{
    /// <summary>Attachments whose content is looked up once all contents are known.</summary>
    private readonly List<KdbxAttachment> _references = [];

    private int _groups;
    private int _entries;
    private int _historyEntries;
    private int _attachments;

    internal DatabaseContents Contents => new(_groups, _entries, _historyEntries, _attachments);

    /// <summary>Gives each attachment the content its number names.</summary>
    internal void Resolve(Dictionary<int, SecretValue> contents)
    {
        foreach (var attachment in _references)
        {
            attachment.Content = contents.GetValueOrDefault(attachment.Reference!.Value);
            if (attachment.Content is null)
            {
                cursor.Note(ReadOnlyReason.MissingContent);
            }
        }
    }

    internal KdbxGroup ReadGroup()
    {
        _groups++;
        cursor.CheckObjects(_groups);
        var group = new KdbxGroup();
        var children = cursor.Enter(group);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "UUID" when group.Id is null:
                    group.Id = children.Value(ValueText.Id);
                    break;
                case "Name" when group.Name is null:
                    group.Name = cursor.ReadString();
                    break;
                case "Notes" when group.Notes is null:
                    group.Notes = cursor.ReadString();
                    break;
                case "IconID" when group.Icon is null:
                    group.Icon = children.Value(ValueText.Int32);
                    break;
                case "CustomIconUUID" when group.CustomIcon is null:
                    group.CustomIcon = children.Value(ValueText.Id);
                    break;
                case "Times" when group.Times is null:
                    group.Times = ReadTimes();
                    break;
                case "IsExpanded" when group.IsExpanded is null:
                    group.IsExpanded = children.Value(ValueText.Boolean);
                    break;
                case "DefaultAutoTypeSequence" when group.DefaultAutoTypeSequence is null:
                    group.DefaultAutoTypeSequence = cursor.ReadString();
                    break;
                case "EnableAutoType" when group.EnableAutoType is null:
                    group.EnableAutoType = children.Value(ValueText.Inherited);
                    break;
                case "EnableSearching" when group.EnableSearching is null:
                    group.EnableSearching = children.Value(ValueText.Inherited);
                    break;
                case "LastTopVisibleEntry" when group.LastTopVisibleEntry is null:
                    group.LastTopVisibleEntry = children.Value(ValueText.Id);
                    break;
                case "PreviousParentGroup" when group.PreviousParentGroup is null:
                    group.PreviousParentGroup = children.Value(ValueText.Id);
                    break;
                case "Tags" when group.Tags is null:
                    group.Tags = cursor.ReadString();
                    break;
                case "CustomData" when group.CustomData is null:
                    group.CustomData = CustomDataReader.Read(cursor);
                    break;
                case "Entry":
                    _entries++;
                    group.Entries.Add(ReadEntry());
                    break;
                case "Group":
                    group.Groups.Add(ReadGroup());
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        if (group.Id is null)
        {
            cursor.Note(ReadOnlyReason.MissingContent);
        }
        return group;
    }

    private KdbxEntry ReadEntry()
    {
        cursor.CheckObjects(_entries + _historyEntries);
        var entry = new KdbxEntry();
        var children = cursor.Enter(entry);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "UUID" when entry.Id is null:
                    entry.Id = children.Value(ValueText.Id);
                    break;
                case "IconID" when entry.Icon is null:
                    entry.Icon = children.Value(ValueText.Int32);
                    break;
                case "CustomIconUUID" when entry.CustomIcon is null:
                    entry.CustomIcon = children.Value(ValueText.Id);
                    break;
                case "ForegroundColor" when entry.ForegroundColor is null:
                    entry.ForegroundColor = cursor.ReadString();
                    break;
                case "BackgroundColor" when entry.BackgroundColor is null:
                    entry.BackgroundColor = cursor.ReadString();
                    break;
                case "OverrideURL" when entry.OverrideUrl is null:
                    entry.OverrideUrl = cursor.ReadString();
                    break;
                case "QualityCheck" when entry.QualityCheck is null:
                    entry.QualityCheck = children.Value(ValueText.Boolean);
                    break;
                case "Tags" when entry.Tags is null:
                    entry.Tags = cursor.ReadString();
                    break;
                case "PreviousParentGroup" when entry.PreviousParentGroup is null:
                    entry.PreviousParentGroup = children.Value(ValueText.Id);
                    break;
                case "Times" when entry.Times is null:
                    entry.Times = ReadTimes();
                    break;
                case "String":
                    entry.Fields.Add(ReadField());
                    break;
                case "Binary":
                    entry.Attachments.Add(ReadAttachment());
                    break;
                case "AutoType" when entry.AutoType is null:
                    entry.AutoType = ReadAutoType();
                    break;
                case "CustomData" when entry.CustomData is null:
                    entry.CustomData = CustomDataReader.Read(cursor);
                    break;
                case "History" when entry.History is null:
                    entry.History = ReadHistory();
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        if (entry.Id is null)
        {
            cursor.Note(ReadOnlyReason.MissingContent);
        }
        return entry;
    }

    private KdbxList<KdbxEntry> ReadHistory()
    {
        var history = new KdbxList<KdbxEntry>();
        var children = cursor.Enter(history);
        while (children.Next())
        {
            if (children.Name == "Entry")
            {
                _historyEntries++;
                history.Items.Add(ReadEntry());
            }
            else
            {
                children.Unknown();
            }
        }
        return history;
    }

    private KdbxTimes ReadTimes()
    {
        var times = new KdbxTimes();
        var children = cursor.Enter(times);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "CreationTime" when times.Created is null:
                    times.Created = children.Value(ValueText.Time);
                    break;
                case "LastModificationTime" when times.Modified is null:
                    times.Modified = children.Value(ValueText.Time);
                    break;
                case "LastAccessTime" when times.Accessed is null:
                    times.Accessed = children.Value(ValueText.Time);
                    break;
                case "ExpiryTime" when times.Expiry is null:
                    times.Expiry = children.Value(ValueText.Time);
                    break;
                case "Expires" when times.Expires is null:
                    times.Expires = children.Value(ValueText.Boolean);
                    break;
                case "UsageCount" when times.UsageCount is null:
                    times.UsageCount = children.Value(ValueText.UInt64);
                    break;
                case "LocationChanged" when times.LocationChanged is null:
                    times.LocationChanged = children.Value(ValueText.Time);
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        return times;
    }

    private KdbxField ReadField()
    {
        var field = new KdbxField();
        var children = cursor.Enter(field);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "Key" when field.Key is null:
                    field.Key = cursor.ReadString();
                    break;
                case "Value" when field.Value is null:
                    field.Value = cursor.ReadValue();
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        return field;
    }

    private KdbxAttachment ReadAttachment()
    {
        _attachments++;
        cursor.CheckObjects(_attachments);
        var attachment = new KdbxAttachment();
        var children = cursor.Enter(attachment);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "Key" when attachment.Name is null:
                    attachment.Name = cursor.ReadString();
                    break;
                case "Value" when attachment.Reference is null && attachment.Content is null:
                    attachment.Reference = cursor.NumberAttribute("Ref");
                    var content = cursor.ReadAttachment("Ref");
                    if (attachment.Reference is null)
                    {
                        attachment.Content = content;
                        break;
                    }
                    _references.Add(attachment);
                    if (content.Length > 0 || content.IsProtected)
                    {
                        cursor.Note(ReadOnlyReason.UnknownContent);
                    }
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        if (attachment.Reference is null && attachment.Content is null)
        {
            cursor.Note(ReadOnlyReason.MissingContent);
        }
        return attachment;
    }

    private KdbxAutoType ReadAutoType()
    {
        var autoType = new KdbxAutoType();
        var children = cursor.Enter(autoType);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "Enabled" when autoType.Enabled is null:
                    autoType.Enabled = children.Value(ValueText.Boolean);
                    break;
                case "DataTransferObfuscation" when autoType.Obfuscation is null:
                    autoType.Obfuscation = children.Value(ValueText.Int32);
                    break;
                case "DefaultSequence" when autoType.DefaultSequence is null:
                    autoType.DefaultSequence = cursor.ReadString();
                    break;
                case "Association":
                    autoType.Windows.Add(ReadWindow());
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        return autoType;
    }

    private KdbxAutoTypeWindow ReadWindow()
    {
        var window = new KdbxAutoTypeWindow();
        var children = cursor.Enter(window);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "Window" when window.Window is null:
                    window.Window = cursor.ReadString();
                    break;
                case "KeystrokeSequence" when window.Sequence is null:
                    window.Sequence = cursor.ReadString();
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        return window;
    }
}
