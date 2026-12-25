namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>A mock database with every element, header field and dictionary type the model has.</summary>
internal static class FullDocument
{
    private const string Id = "AgAAAAAAAAAAAAAAAAAAAA==";
    private const string Time = "8HBy3Q4AAAA=";

    private const string CustomData =
        "<CustomData>{u}<Item>{u}<Key>Mock</Key><Value>item</Value><LastModificationTime>"
        + Time
        + "</LastModificationTime></Item><Item><Key>Hidden</Key>"
        + "<Value Protected=\"True\">{p:hidden item}</Value></Item></CustomData>";

    private const string Times =
        "<Times>{u}<CreationTime>8HBy3Q4AAAA=</CreationTime>"
        + "<LastModificationTime>8XBy3Q4AAAA=</LastModificationTime>"
        + "<LastAccessTime>8nBy3Q4AAAA=</LastAccessTime><ExpiryTime>83By3Q4AAAA=</ExpiryTime>"
        + "<Expires>True</Expires><UsageCount>18446744073709551615</UsageCount>"
        + "<LocationChanged>9HBy3Q4AAAA=</LocationChanged></Times>";

    /// <summary>The file. Its key derivation is one round of AES-KDF.</summary>
    /// <param name="unknown">
    /// An unknown element, which goes into every element that can have one, or an empty text.
    /// </param>
    internal static MockFile File(string unknown = "")
    {
        var file = new MockFile
        {
            Minor = 1,
            Document = Document.Replace("{u}", unknown, StringComparison.Ordinal),
        }.WithFields4();
        file.InnerFields.Add((3, [0, .. "plain content"u8]));
        file.InnerFields.Add((3, [1, .. "hidden content"u8]));
        file.InnerFields.Add((3, [0]));
        return file.Plus(
            12,
            MockFile.Dictionary(
                (0x04, "UInt32", [1, 2, 3, 4]),
                (0x05, "UInt64", [1, 2, 3, 4, 5, 6, 7, 8]),
                (0x08, "Bool", [1]),
                (0x0C, "Int32", [255, 255, 255, 255]),
                (0x0D, "Int64", [254, 255, 255, 255, 255, 255, 255, 255]),
                (0x18, "Text \u00e9", "\u4e2d"u8.ToArray()),
                (0x42, "Bytes", [9, 8, 7])
            )
        );
    }

    private static string Entry(string history) =>
        $"<Entry>{{u}}<UUID>{Id}</UUID><IconID>5</IconID><CustomIconUUID>{Id}</CustomIconUUID>"
        + "<ForegroundColor>#FF0000</ForegroundColor><BackgroundColor>#00FF00</BackgroundColor>"
        + "<OverrideURL>mock://a?b&amp;c</OverrideURL><QualityCheck>False</QualityCheck>"
        + $"<Tags>one;two</Tags><PreviousParentGroup>{Id}</PreviousParentGroup>{Times}"
        + "<String>{u}<Key>Title</Key><Value>Mock &lt;title&gt; &quot;'&#xD;&#xA;&#x9;]]&gt;</Value>"
        + "</String><String><Key>Password</Key><Value Protected=\"True\">{p:mock \u5bc6}</Value></String>"
        + "<String><Key>Empty</Key><Value/></String><String><Key>No value</Key></String>"
        + "<String><Key>Empty hidden</Key><Value Protected=\"True\"/></String>"
        + "<Binary>{u}<Key>a.txt</Key><Value Ref=\"0\"/></Binary>"
        + "<Binary><Key>b.txt</Key><Value Ref=\"1\"/></Binary>"
        + "<Binary><Key>empty</Key><Value Ref=\"2\"/></Binary>"
        + "<Binary><Key>in place</Key><Value>AQID</Value></Binary>"
        + "<AutoType><Enabled>True</Enabled><DataTransferObfuscation>1</DataTransferObfuscation>"
        + "<DefaultSequence>{USERNAME}</DefaultSequence>{u}<Association><Window>W*</Window>"
        + $"<KeystrokeSequence>S</KeystrokeSequence>{{u}}</Association></AutoType>{CustomData}"
        + $"{history}</Entry>";

    private static string Document { get; } =
        "<KeePassFile>{u}<Meta><Generator>Mock</Generator>{u}"
        + $"<SettingsChanged>{Time}</SettingsChanged><DatabaseName>Name</DatabaseName>"
        + $"<DatabaseNameChanged>{Time}</DatabaseNameChanged>"
        + "<DatabaseDescription>Description</DatabaseDescription>"
        + $"<DatabaseDescriptionChanged>{Time}</DatabaseDescriptionChanged>"
        + "<DefaultUserName>user</DefaultUserName>"
        + $"<DefaultUserNameChanged>{Time}</DefaultUserNameChanged>"
        + "<MaintenanceHistoryDays>365</MaintenanceHistoryDays><Color>#112233</Color>"
        + $"<MasterKeyChanged>{Time}</MasterKeyChanged><MasterKeyChangeRec>-1</MasterKeyChangeRec>"
        + "<MasterKeyChangeForce>99</MasterKeyChangeForce>"
        + "<MasterKeyChangeForceOnce>True</MasterKeyChangeForceOnce><MemoryProtection>"
        + "<ProtectTitle>True</ProtectTitle><ProtectUserName>False</ProtectUserName>"
        + "<ProtectPassword>True</ProtectPassword><ProtectURL>True</ProtectURL>"
        + "<ProtectNotes>False</ProtectNotes>{u}</MemoryProtection><CustomIcons>{u}<Icon>"
        + $"<UUID>{Id}</UUID><Data>AQIDBA==</Data><Name>Icon</Name>{{u}}"
        + $"<LastModificationTime>{Time}</LastModificationTime></Icon></CustomIcons>"
        + $"<RecycleBinEnabled>True</RecycleBinEnabled><RecycleBinUUID>{Id}</RecycleBinUUID>"
        + $"<RecycleBinChanged>{Time}</RecycleBinChanged>"
        + $"<EntryTemplatesGroup>{Id}</EntryTemplatesGroup>"
        + $"<EntryTemplatesGroupChanged>{Time}</EntryTemplatesGroupChanged>"
        + "<HistoryMaxItems>10</HistoryMaxItems><HistoryMaxSize>6291456</HistoryMaxSize>"
        + $"<LastSelectedGroup>{Id}</LastSelectedGroup>"
        + $"<LastTopVisibleGroup>{Id}</LastTopVisibleGroup>{CustomData}</Meta><Root>{{u}}<Group>"
        + $"{{u}}<UUID>AQAAAAAAAAAAAAAAAAAAAA==</UUID><Name>Root</Name><Notes>N</Notes>"
        + $"<IconID>48</IconID><CustomIconUUID>{Id}</CustomIconUUID>{Times}"
        + "<IsExpanded>True</IsExpanded><DefaultAutoTypeSequence>S</DefaultAutoTypeSequence>"
        + "<EnableAutoType>null</EnableAutoType><EnableSearching>false</EnableSearching>"
        + $"<LastTopVisibleEntry>{Id}</LastTopVisibleEntry>"
        + $"<PreviousParentGroup>{Id}</PreviousParentGroup><Tags>t</Tags>{CustomData}"
        + Entry($"<History>{{u}}{Entry("")}{Entry("")}</History>")
        + $"<Group><UUID>{Id}</UUID><EnableSearching>true</EnableSearching>{{u}}</Group></Group>"
        + $"<DeletedObjects>{{u}}<DeletedObject><UUID>{Id}</UUID>"
        + $"<DeletionTime>{Time}</DeletionTime>{{u}}</DeletedObject></DeletedObjects></Root>"
        + "{u}</KeePassFile>";
}
