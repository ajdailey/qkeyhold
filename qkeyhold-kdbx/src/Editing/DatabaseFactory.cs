using System.Security.Cryptography;
using QKeyhold.Core.Databases;
using QKeyhold.Kdbx.Memory;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Xml;

namespace QKeyhold.Kdbx.Editing;

/// <summary>Creates a database in memory.</summary>
internal static class DatabaseFactory
{
    /// <summary>The standard icon of a folder.</summary>
    internal const int FolderIcon = 48;

    /// <summary>Creates it.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="limits">Bounds the memory of the values added later.</param>
    /// <param name="now">The time of its creation.</param>
    internal static KdbxDatabase Create(NewDatabase settings, KdbxLimits limits, DateTimeOffset now)
    {
        if (
            settings.Header is not { Major: 4, Minor: 0 or 1 }
            || !Enum.IsDefined(settings.Header.Cipher)
            || !Enum.IsDefined(settings.Header.KeyDerivation.Function)
            || settings.HistoryMaxItems < -1
            || settings.HistoryMaxSize < -1
            || !XmlText.IsStorable(settings.Name)
            || !XmlText.IsStorable(settings.RootGroupName)
        )
        {
            throw new ArgumentException("A setting is invalid.", nameof(settings));
        }
        var time = Clock.Seconds(now);
#pragma warning disable CA2000 // The database disposes the pool.
        return new KdbxDatabase(new SecretPool(new Budget(limits, CancellationToken.None)))
#pragma warning restore CA2000
        {
            FileHeader = new KdbxHeader { Summary = settings.Header },
            InnerCipher = InnerCipherKind.ChaCha20,
            Attachments = new Dictionary<int, SecretValue>(),
            ReadOnlyReasons = [],
            Meta = new KdbxMeta
            {
                SettingsChanged = time,
                DatabaseName = settings.Name,
                DatabaseNameChanged = time,
                // KeePass takes the time it opens the file for each one that is missing.
                DatabaseDescriptionChanged = time,
                DefaultUserNameChanged = time,
                MaintenanceHistoryDays = 365,
                MasterKeyChanged = time,
                MasterKeyChangeRec = -1,
                MasterKeyChangeForce = -1,
                MemoryProtection = new KdbxMemoryProtection
                {
                    Title = false,
                    UserName = false,
                    Password = true,
                    Url = false,
                    Notes = false,
                },
                RecycleBinEnabled = settings.HasRecycleBin,
                RecycleBin = Guid.Empty,
                RecycleBinChanged = time,
                EntryTemplatesGroup = Guid.Empty,
                EntryTemplatesGroupChanged = time,
                HistoryMaxItems = settings.HistoryMaxItems,
                HistoryMaxSize = settings.HistoryMaxSize,
            },
            Root = new KdbxRoot { Group = NewGroup(settings.RootGroupName, time) },
        };
    }

    /// <summary>Creates a group with a new identity.</summary>
    internal static KdbxGroup NewGroup(string name, DateTime time) =>
        new()
        {
            Id = NewId(),
            Name = name,
            Icon = FolderIcon,
            IsExpanded = true,
            EnableAutoType = KdbxInherited.Inherit,
            EnableSearching = KdbxInherited.Inherit,
            Times = NewTimes(time),
        };

    /// <summary>The times of a new item, which does not expire.</summary>
    internal static KdbxTimes NewTimes(DateTime time) =>
        new()
        {
            Created = time,
            Modified = time,
            Accessed = time,
            Expiry = time,
            Expires = false,
            UsageCount = 0,
            LocationChanged = time,
        };

    /// <summary>A random identity.</summary>
    internal static Guid NewId() => new(RandomNumberGenerator.GetBytes(16));
}
