using System.Globalization;
using System.Security;
using System.Text;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Ui.Tests.Databases;

/// <summary>Mock databases for the windows. Nothing in them belongs to anyone.</summary>
internal static class MockContent
{
    private const string _bin = "AwAAAAAAAAAAAAAAAAAAAA==";

    private static int _last = 100;

    /// <summary>A database like one of a person, with each kind of detail.</summary>
    internal static byte[] Personal()
    {
        var content =
            "<Name>personal</Name><IconID>60</IconID>"
            + Entry("Online bank", "alex.example", "https://bank.example.com", 37, "2026-10-30")
            + Entry(
                "Tax portal",
                "alex.example",
                "https://tax.example.com",
                67,
                "2025-04-11",
                Expiry("2026-01-31")
            )
            + Group(
                "Mail",
                19,
                Entry(
                    "Mail example.com",
                    "alex.example",
                    "https://mail.example.com",
                    19,
                    "2026-12-18",
                    Expiry("2027-12-01"),
                    "<Tags>mail;daily</Tags>"
                        + Field(
                            "Notes",
                            "Main mailbox. The mail program uses port 993 for incoming and port 465 for outgoing mail."
                        )
                        + Field("Recovery code", "mock", isProtected: true)
                        + "<Binary><Key>server-settings.txt</Key><Value Ref=\"0\"/></Binary>"
                )
                    + Entry(
                        "Mail for newsletters",
                        "alex.news",
                        "https://news.example.com/",
                        25,
                        "2026-01-09"
                    )
                    + Entry(
                        "Webmail, old account",
                        "alex.old",
                        "https://webmail.example.com",
                        19,
                        "2024-05-16"
                    )
            )
            + Group(
                "Websites",
                1,
                Entry(
                    "Forum example.com",
                    "alex.example",
                    "https://forum.example.com",
                    5,
                    "2026-03-27"
                )
                    + Entry(
                        "Photo album shared with the family and with all neighbors from the street",
                        "alex.example",
                        "https://photos.example.com",
                        55,
                        "2026-07-05"
                    )
                    + Group(
                        "Shops",
                        47,
                        Entry(
                            "Shop example.com",
                            "alex.example",
                            "https://shop.example.com",
                            47,
                            "2026-12-01"
                        )
                            + Entry(
                                "Travel tickets",
                                "alex.example",
                                "https://tickets.example.com",
                                1,
                                "2026-09-23"
                            )
                    ),
                isOpen: true
            )
            + Group("Money", 66, "")
            + Group(
                "Home network",
                35,
                Entry("Home router", "admin", "https://router.example.com", 35, "2026-06-14")
                    + Entry("Backup drive", "alex", "https://nas.example.com", 27, "2026-11-02")
            )
            + Group(
                "Club",
                61,
                Entry(
                    "Club members area",
                    "alex.example",
                    "https://club.example.com",
                    61,
                    "2026-08-19"
                )
            )
            + $"<Group><UUID>{_bin}</UUID><Name>Recycle bin</Name><IconID>43</IconID>"
            + Entry("Old shop", "alex", "https://old.example.com", 0, "2023-02-01")
            + "</Group>";
        var file = MockFile.Version4(
            MockFile.Wrap(
                content,
                $"<RecycleBinEnabled>True</RecycleBinEnabled><RecycleBinUUID>{_bin}</RecycleBinUUID>"
            )
        );
        file.InnerFields.Add((3, [0, .. new byte[1800]]));
        return file.Build();
    }

    /// <summary>A large database with a group for each 1,000 entries.</summary>
    internal static byte[] Large(int entries)
    {
        var random = new SeededRandom(TestSettings.FuzzSeed);
        var text = new StringBuilder("<KeePassFile><Meta/><Root><Group>").Append(Id());
        for (var i = 0; i < entries; i++)
        {
            if (i % 1000 == 0)
            {
                text.Append(i == 0 ? "" : "</Group>")
                    .Append(CultureInfo.InvariantCulture, $"<Group>{Id()}<Name>Group {i}</Name>");
            }
            var number = random.Next(1_000_000);
            text.Append(
                Entry(
                        $"Mock {number}",
                        $"user-{number % 977}",
                        $"https://host-{number}.example.invalid/"
                    )
                    .Replace("Protected=\"True\"", "", StringComparison.Ordinal)
            );
        }
        text.Append("</Group></Group></Root></KeePassFile>");
        return new MockFile
        {
            RawDocument = Encoding.UTF8.GetBytes(text.ToString()),
            BlockSize = 1 << 20,
        }
            .WithFields4()
            .Build();
    }

    /// <summary>A database with these children of the root group.</summary>
    internal static byte[] With(string content) =>
        MockFile.Version4(MockFile.Wrap(content)).Build();

    internal static string Group(string name, int icon, string content, bool isOpen = false) =>
        $"<Group>{Id()}<Name>{SecurityElement.Escape(name)}</Name><IconID>{icon}</IconID>"
        + $"<IsExpanded>{isOpen}</IsExpanded>{content}</Group>";

    internal static string Entry(
        string title,
        string userName = "",
        string address = "",
        int icon = 0,
        string changed = "2026-12-01",
        string times = "",
        string more = ""
    ) =>
        $"<Entry>{Id()}<IconID>{icon}</IconID>"
        // At noon the day is the same in most time zones.
        + $"<Times><LastModificationTime>{changed}T12:00:00Z</LastModificationTime>{times}</Times>"
        + more
        + Field("Title", title)
        + Field("UserName", userName)
        + Field("Password", $"mock-{title.Length}", isProtected: true)
        + Field("URL", address)
        + "</Entry>";

    internal static string Field(string name, string value, bool isProtected = false) =>
        $"<String><Key>{SecurityElement.Escape(name)}</Key>"
        + $"<Value Protected=\"{isProtected}\">"
        + (isProtected ? $"{{p:{value}}}" : SecurityElement.Escape(value))
        + "</Value></String>";

    internal static string Expiry(string day) =>
        $"<Expires>True</Expires><ExpiryTime>{day}T12:00:00Z</ExpiryTime>";

    /// <summary>A database without identities is for reading only.</summary>
    private static string Id()
    {
        var id = new byte[16];
        BitConverter.TryWriteBytes(id, ++_last);
        return $"<UUID>{Convert.ToBase64String(id)}</UUID>";
    }
}
