using QKeyhold.Core.Util.Os;
using Tmds.DBus.Protocol;

namespace QKeyhold.Ui.Platform;

/// <summary>What logind tells of the session of the user.</summary>
/// <param name="id">The name logind has for the session, or null.</param>
internal sealed class LinuxSession(string? id)
{
    private const string _logind = "org.freedesktop.login1";
    private const string _manager = "/org/freedesktop/login1";
    private const string _managerType = "org.freedesktop.login1.Manager";
    private const string _sessionType = "org.freedesktop.login1.Session";
    private const string _properties = "org.freedesktop.DBus.Properties";

    /// <summary>Writes the arguments of a call.</summary>
    private delegate void Write(ref MessageWriter writer);

    /// <summary>Follows the lock of the session, and another session that takes the screen.</summary>
    /// <param name="bus">The bus with logind.</param>
    /// <param name="told">Takes each lock.</param>
    /// <param name="wasLost">Whether a lock can have come while nobody listened, which is asked for then.</param>
    /// <returns>False when logind knows no session of the user.</returns>
    internal async Task<bool> FollowAsync(
        DBusConnection bus,
        Action<DesktopChange, Action> told,
        bool wasLost
    )
    {
        if (await FindSessionAsync(bus).ConfigureAwait(false) is not { } path)
        {
            return false;
        }
        await bus.WatchSignalAsync(
                _logind,
                path,
                _properties,
                "PropertiesChanged",
                static (Message message, object? _) => IsLocked(message),
                (Notification<bool> note) =>
                {
                    if (note is { HasValue: true, Value: true })
                    {
                        told(DesktopChange.Locks, () => { });
                    }
                },
                ObserverFlags.None,
                emitOnCapturedContext: false
            )
            .ConfigureAwait(false);
        await bus.WatchSignalAsync(
                _logind,
                path,
                _sessionType,
                "Lock",
                note =>
                {
                    if (!note.IsCompletion)
                    {
                        told(DesktopChange.Locks, () => { });
                    }
                },
                ObserverFlags.None,
                emitOnCapturedContext: false
            )
            .ConfigureAwait(false);
        if (wasLost && await IsLockedAsync(bus, path).ConfigureAwait(false))
        {
            // Nobody has told of it.
            told(DesktopChange.Locks, () => { });
        }
        return true;
    }

    private static async Task<bool> IsLockedAsync(DBusConnection bus, string session)
    {
        try
        {
            return await bus.CallMethodAsync(
                    CreateCall(),
                    static (Message message, object? _) =>
                        message.SignatureAsString == "a{sv}"
                        && IsLocked(message.GetBodyReader().ReadDictionaryOfStringToVariantValue()),
                    null
                )
                .ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            // The signals tell of the next lock all the same.
            return false;
        }

        MessageBuffer CreateCall()
        {
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(_logind, session, _properties, "GetAll", "s");
            writer.WriteString(_sessionType);
            return writer.CreateMessage();
        }
    }

    /// <summary>Whether a change says that the session is locked now, or that another one has the screen.</summary>
    private static bool IsLocked(Message message)
    {
        if (message.SignatureAsString != "sa{sv}as")
        {
            return false;
        }
        var reader = message.GetBodyReader();
        return reader.ReadString() == _sessionType
            && IsLocked(reader.ReadDictionaryOfStringToVariantValue());
    }

    private static bool IsLocked(Dictionary<string, VariantValue> changed)
    {
        return Has("LockedHint", true) || Has("Active", false);

        bool Has(string name, bool value) =>
            changed.TryGetValue(name, out var found)
            && found.Type == VariantValueType.Bool
            && found.GetBool() == value;
    }

    /// <summary>
    /// The path of the session: of its name, of this process, or the one with the screen of this user. A
    /// program that the desktop starts as a service is in no session itself.
    /// </summary>
    private async Task<string?> FindSessionAsync(DBusConnection bus)
    {
        if (id is { Length: > 0 } name)
        {
            var byName = await AskAsync("GetSession", "s", (ref MessageWriter writer) =>
                    writer.WriteString(name)
                )
                .ConfigureAwait(false);
            if (byName is not null)
            {
                return byName;
            }
        }
        return await AskAsync("GetSessionByPID", "u", (ref MessageWriter writer) =>
                writer.WriteUInt32((uint)Environment.ProcessId)
            )
            .ConfigureAwait(false)
            ?? await AskDisplayAsync(bus).ConfigureAwait(false);

        async Task<string?> AskAsync(string method, string types, Write write)
        {
            try
            {
                return await bus.CallMethodAsync(
                        CreateCall(),
                        // The next question can have an answer of the right type.
                        static (Message message, object? _) =>
                            message.SignatureAsString == "o"
                                ? message.GetBodyReader().ReadObjectPathAsString()
                                : null,
                        null
                    )
                    .ConfigureAwait(false);
            }
            catch (DBusErrorReplyException)
            {
                // No such session. The next question can have an answer.
                return null;
            }

            MessageBuffer CreateCall()
            {
                var writer = bus.GetMessageWriter();
                try
                {
                    writer.WriteMethodCallHeader(_logind, _manager, _managerType, method, types);
                    write(ref writer);
                    return writer.CreateMessage();
                }
                finally
                {
                    writer.Dispose();
                }
            }
        }
    }

    private static async Task<string?> AskDisplayAsync(DBusConnection bus)
    {
        try
        {
            return await bus.CallMethodAsync(
                    CreateCall(),
                    static (Message message, object? _) =>
                    {
                        if (message.SignatureAsString != "v")
                        {
                            return null;
                        }
                        var value = message.GetBodyReader().ReadVariantValue();
                        // Name and path of the session; the name is empty without one.
                        return
                            value is { Type: VariantValueType.Struct, Count: 2 }
                            && value.GetItem(0) is { Type: VariantValueType.String } name
                            && value.GetItem(1) is { Type: VariantValueType.ObjectPath } path
                            && name.GetString().Length > 0
                            ? path.GetObjectPathAsString()
                            : null;
                    },
                    null
                )
                .ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            // No logind, or an older one.
            return null;
        }

        MessageBuffer CreateCall()
        {
            using var writer = bus.GetMessageWriter();
            writer.WriteMethodCallHeader(
                _logind,
                _manager + "/user/self",
                _properties,
                "Get",
                "ss"
            );
            writer.WriteString("org.freedesktop.login1.User");
            writer.WriteString("Display");
            return writer.CreateMessage();
        }
    }
}
