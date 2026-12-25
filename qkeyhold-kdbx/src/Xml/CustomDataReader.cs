using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Xml;

/// <summary>Reads the data other programs store in the database, a group or an entry.</summary>
internal static class CustomDataReader
{
    internal static KdbxList<KdbxCustomData> Read(XmlCursor cursor)
    {
        var list = new KdbxList<KdbxCustomData>();
        var children = cursor.Enter(list);
        while (children.Next())
        {
            if (children.Name == "Item")
            {
                list.ItemList.Add(ReadItem(cursor));
                cursor.CheckObjects(list.Items.Count);
            }
            else
            {
                children.Unknown();
            }
        }
        return list;
    }

    private static KdbxCustomData ReadItem(XmlCursor cursor)
    {
        var item = new KdbxCustomData();
        var children = cursor.Enter(item);
        while (children.Next())
        {
            switch (children.Name)
            {
                case "Key" when item.Key is null:
                    item.Key = cursor.ReadString();
                    break;
                case "Value" when item.Value is null:
                    item.Value = cursor.ReadValue();
                    break;
                case "LastModificationTime" when item.LastModificationTime is null:
                    item.LastModificationTime = children.Value(ValueText.Time);
                    break;
                default:
                    children.Unknown();
                    break;
            }
        }
        return item;
    }
}
