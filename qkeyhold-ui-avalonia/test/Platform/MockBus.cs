using System.Diagnostics;
using System.IO.Pipes;
using Tmds.DBus.Protocol;

namespace QKeyhold.Ui.Tests.Platform;

/// <summary>
/// A message bus of the test alone, in its temporary folder, with a mock logind. Nothing on it can reach the
/// session or the system of the account.
/// </summary>
internal sealed class MockBus : IAsyncDisposable, IPathMethodHandler
{
    internal const string Session = "/org/freedesktop/login1/session/_31";

    private const string _manager = "org.freedesktop.login1.Manager";

    private readonly TemporaryFolder _folder = new();
    private readonly List<(AnonymousPipeServerStream Pipe, Task End)> _delays = [];
    private ChildProcess? _daemon;
    private DBusConnection? _logind;

    /// <summary>Where the daemon is, or null when this computer has none.</summary>
    internal static string? Daemon { get; } =
        new[] { "/usr/bin/dbus-daemon", "/bin/dbus-daemon" }.FirstOrDefault(File.Exists);

    internal string Address => $"unix:path={_folder.File("bus")}";

    /// <summary>Whether logind finds the session by its name.</summary>
    internal bool HasName { get; set; } = true;

    /// <summary>Whether logind finds the session of the process.</summary>
    internal bool HasProcess { get; set; } = true;

    /// <summary>Whether logind takes each question and answers none.</summary>
    internal bool IsSilent { get; set; }

    /// <summary>The call that logind answers with a value of another type, or null.</summary>
    internal string? Mistaken { get; set; }

    /// <summary>What logind says of the session when it is asked.</summary>
    internal bool IsLocked { get; set; }

    /// <summary>The number of delays that were asked for.</summary>
    internal int Delays
    {
        get
        {
            lock (_delays)
            {
                return _delays.Count;
            }
        }
    }

    public string Path => "/org/freedesktop/login1";

    public bool HandlesChildPaths => true;

    /// <summary>Starts the bus, with logind or empty.</summary>
    internal async Task StartAsync(bool hasLogind)
    {
        var settings = _folder.File("bus.conf");
        await File.WriteAllTextAsync(
            settings,
            $"""
            <!DOCTYPE busconfig PUBLIC "-//freedesktop//DTD D-Bus Bus Configuration 1.0//EN"
             "http://www.freedesktop.org/standards/dbus/1.0/busconfig.dtd">
            <busconfig>
              <type>session</type>
              <listen>{Address}</listen>
              <policy context="default">
                <allow send_destination="*" eavesdrop="true"/>
                <allow eavesdrop="true"/>
                <allow own="*"/>
              </policy>
            </busconfig>
            """
        );
        _daemon = ChildProcess.Start(
            new ProcessStartInfo(Daemon!, ["--nofork", "--nopidfile", $"--config-file={settings}"])
        );
        // The file of the socket is there a moment before the daemon listens.
        await _daemon.Until(Wait.Until(CanConnectAsync));
        if (hasLogind)
        {
            _logind = await ConnectAsync("org.freedesktop.login1");
            _logind.AddMethodHandler(this);
        }
    }

    /// <summary>Ends the daemon, and starts another one at the same address.</summary>
    internal async Task RestartAsync()
    {
        await StopAsync();
        await StartAsync(hasLogind: true);
    }

    /// <summary>Ends the daemon.</summary>
    internal async Task StopAsync()
    {
        _logind!.Dispose();
        await _daemon!.DisposeAsync();
        File.Delete(_folder.File("bus"));
    }

    /// <summary>Lets nobody connect any more. The connections there are stay.</summary>
    internal void Close() => File.Delete(_folder.File("bus"));

    internal async Task<DBusConnection> ConnectAsync(string name)
    {
        var bus = new DBusConnection(Address);
        await bus.ConnectAsync();
        await bus.RequestNameAsync(name);
        return bus;
    }

    /// <summary>Tells of the sleep or the wake.</summary>
    internal void Sleep(bool starts) => Send(_logind!, Path, _manager, "PrepareForSleep", starts);

    internal void Lock(string session) =>
        Send(_logind!, session, "org.freedesktop.login1.Session", "Lock", null);

    /// <summary>Tells of a property of the session.</summary>
    internal void Change(string property, bool value)
    {
        using var writer = _logind!.GetMessageWriter();
        writer.WriteSignalHeader(
            null,
            Session,
            "org.freedesktop.DBus.Properties",
            "PropertiesChanged",
            "sa{sv}as"
        );
        writer.WriteString("org.freedesktop.login1.Session");
        var changed = writer.WriteDictionaryStart();
        writer.WriteDictionaryEntryStart();
        writer.WriteString(property);
        writer.WriteVariantBool(value);
        writer.WriteDictionaryEnd(changed);
        writer.WriteArray(Array.Empty<string>());
        Assert.True(_logind.TrySendMessage(writer.CreateMessage()));
    }

    /// <summary>Sends each signal of logind without what it should hold.</summary>
    internal void SendDamaged()
    {
        Send(_logind!, Path, _manager, "PrepareForSleep", null);
        Send(_logind!, Session, "org.freedesktop.DBus.Properties", "PropertiesChanged", null);
        Send(_logind!, Session, "org.freedesktop.DBus.Properties", "PropertiesChanged", true);
    }

    internal static void Send(
        DBusConnection from,
        string path,
        string type,
        string signal,
        bool? value
    )
    {
        using var writer = from.GetMessageWriter();
        writer.WriteSignalHeader(null, path, type, signal, value is null ? null : "b");
        if (value is { } sent)
        {
            writer.WriteBool(sent);
        }
        Assert.True(from.TrySendMessage(writer.CreateMessage()));
    }

    /// <summary>Waits until a delay is given back, which lets a computer sleep.</summary>
    internal Task ReleasedAsync(int number) => End(number).Bounded();

    /// <summary>Whether a delay is held.</summary>
    internal bool IsHeld(int number) => !End(number).IsCompleted;

    public ValueTask HandleMethodAsync(MethodContext context)
    {
        if (IsSilent)
        {
            context.DisposesAsynchronously = true;
            return default;
        }
        switch (context.Request.MemberAsString)
        {
            case { } member when member == Mistaken:
                // A property comes in a variant, as it should.
                using (var reply = context.CreateReplyWriter(member == "Get" ? "v" : "s"))
                {
                    if (member == "Get")
                    {
                        reply.WriteVariantString("mock");
                    }
                    else
                    {
                        reply.WriteString("mock");
                    }
                    context.Reply(reply.CreateMessage());
                }
                break;
            case "GetAll":
                using (var reply = context.CreateReplyWriter("a{sv}"))
                {
                    var all = reply.WriteDictionaryStart();
                    reply.WriteDictionaryEntryStart();
                    reply.WriteString("LockedHint");
                    reply.WriteVariantBool(IsLocked);
                    reply.WriteDictionaryEnd(all);
                    context.Reply(reply.CreateMessage());
                }
                break;
            case "Inhibit":
                Inhibit(context);
                break;
            case "GetSession" when HasName:
            case "GetSessionByPID" when HasProcess:
                using (var reply = context.CreateReplyWriter("o"))
                {
                    reply.WriteObjectPath(Session);
                    context.Reply(reply.CreateMessage());
                }
                break;
            case "Get":
                using (var reply = context.CreateReplyWriter("v"))
                {
                    reply.WriteSignature("(so)");
                    reply.WriteStructureStart();
                    reply.WriteString("1");
                    reply.WriteObjectPath(Session);
                    context.Reply(reply.CreateMessage());
                }
                break;
            default:
                context.ReplyError("org.freedesktop.login1.NoSuchSession", "mock");
                break;
        }
        return default;
    }

    public async ValueTask DisposeAsync()
    {
        _logind?.Dispose();
        if (_daemon is not null)
        {
            await _daemon.DisposeAsync();
        }
        lock (_delays)
        {
            _delays.ForEach(delay => delay.Pipe.Dispose());
        }
        _folder.Dispose();
    }

    private async Task<bool> CanConnectAsync()
    {
        using var bus = new DBusConnection(Address);
        try
        {
            await bus.ConnectAsync();
            return true;
        }
        catch (DBusConnectFailedException)
        {
            // It does not listen yet.
            return false;
        }
    }

    private Task End(int number)
    {
        lock (_delays)
        {
            return _delays[number].End;
        }
    }

    private void Inhibit(MethodContext context)
    {
        var reader = context.Request.GetBodyReader();
        Assert.Equal("sleep", reader.ReadString());
        Assert.Equal("QKeyhold", reader.ReadString());
        reader.ReadString();
        Assert.Equal("delay", reader.ReadString());
        // The end of the pipe comes when the last one who has it closes it.
        var delay = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.None);
        using (var reply = context.CreateReplyWriter("h"))
        {
            reply.WriteHandle(delay.ClientSafePipeHandle);
            context.Reply(reply.CreateMessage());
        }
        lock (_delays)
        {
            _delays.Add((delay, delay.ReadAsync(new byte[1]).AsTask()));
        }
    }
}
