using System.Net.Sockets;

namespace QKeyhold.Testing;

/// <summary>What a path can lead to besides a file. The test is skipped on Windows.</summary>
public enum SpecialKind
{
    /// <summary>A named pipe that nobody writes to.</summary>
    Pipe,

    /// <summary>A socket.</summary>
    Socket,

    /// <summary>A device without an end.</summary>
    Device,
}

/// <summary>Makes them.</summary>
internal static class SpecialFile
{
    /// <summary>Makes one, a link in the case of a device.</summary>
    internal static async Task MakeAsync(SpecialKind kind, string path)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has none in a folder.");
        switch (kind)
        {
            case SpecialKind.Pipe:
                var (code, _, text) = await ChildTest.TryAsync("mkfifo", [path]);
                Assert.SkipWhen(
                    code != 0
                        && (
                            text.Contains("not supported", StringComparison.OrdinalIgnoreCase)
                            || text.Contains("not implemented", StringComparison.OrdinalIgnoreCase)
                            || text.Contains("not permitted", StringComparison.OrdinalIgnoreCase)
                        ),
                    "This drive has no pipes."
                );
                Assert.True(code == 0, text);
                break;
            case SpecialKind.Socket:
                using (
                    var socket = new Socket(
                        AddressFamily.Unix,
                        SocketType.Stream,
                        ProtocolType.Unspecified
                    )
                )
                {
                    // .NET deletes the path of a bound socket when it is disposed, so it is moved.
                    try
                    {
                        socket.Bind(new UnixDomainSocketEndPoint(path + "s"));
                    }
                    catch (SocketException e)
                        when (e.SocketErrorCode
                                is SocketError.OperationNotSupported
                                    or SocketError.AccessDenied
                                    or SocketError.SocketError
                        )
                    {
                        Assert.Skip("This drive has no sockets.");
                    }
                    File.Move(path + "s", path);
                }
                break;
            default:
                File.CreateSymbolicLink(path, "/dev/zero");
                break;
        }
    }

    /// <summary>Ends an open of a pipe that waits for a writer, so that no thread stays behind.</summary>
    internal static void Release(SpecialKind kind, string path)
    {
        if (kind == SpecialKind.Pipe && File.Exists(path))
        {
            // Reading and writing never waits.
            using var both = new FileStream(
                path,
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.ReadWrite
            );
        }
    }
}
