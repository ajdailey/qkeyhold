using System.Text;
using QKeyhold.Core.IO;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Logging;

/// <summary>
/// The debug log file, <c>qkeyhold.log</c> in the log folder, or <c>qkeyhold-&lt;pid&gt;.log</c>
/// while another QKeyhold writes that one. Each line is written at once, so a crash loses none.
/// A link with one of these names that leads out of the folder is refused. Callable from any thread.
/// </summary>
/// <param name="folder">The full path of the log folder; opening the file creates it.</param>
/// <param name="os">Creates the folder and file for the user's account only.</param>
/// <param name="maxBytes">The size past which the file is moved to <c>.1</c>.</param>
public sealed class LogFile(string folder, OsTraits os, long maxBytes = LogFile.DefaultMaxBytes)
{
    /// <summary>The default size limit.</summary>
    public const long DefaultMaxBytes = 10 * 1024 * 1024;

    /// <summary>The age past which another process's unused log file is deleted.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    private readonly Lock _lock = new();
    private FileStream? _stream;
    private string? _path;
    private long _sizeOver;

    /// <summary>The log folder.</summary>
    public string Folder => folder;

    /// <summary>True while lines are written.</summary>
    public bool IsOpen => Volatile.Read(ref _stream) is not null;

    /// <summary>Opens the file for appending; an open file stays as it is.</summary>
    /// <returns>The file's path.</returns>
    /// <exception cref="IOException">
    /// The folder or file cannot be created or opened, or a link leads out of the folder.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">The account may not write there.</exception>
    public string Open()
    {
        lock (_lock)
        {
            if (_stream is not null)
            {
                return _path!;
            }
            os.CreateOwnerOnlyFolder(folder);
            Prune();
            var path = SafePath.Child(folder, "qkeyhold.log", os);
            try
            {
                _stream = OpenAppend(path);
            }
            catch (IOException) when (File.Exists(path))
            {
                path = SafePath.Child(folder, $"qkeyhold-{Environment.ProcessId}.log", os);
                _stream = OpenAppend(path);
            }
            _path = path;
            return path;
        }
    }

    /// <summary>Closes the file.</summary>
    public void Close()
    {
        lock (_lock)
        {
            _stream?.Dispose();
            _stream = null;
        }
    }

    /// <summary>
    /// Appends a line. Nothing happens while the file is closed; a failed write closes it.
    /// </summary>
    /// <param name="line">The line, without its line end.</param>
    public void Write(string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + Environment.NewLine);
        lock (_lock)
        {
            if (_stream is null)
            {
                return;
            }
            try
            {
                if (_stream.Length > 0 && _stream.Length + bytes.Length > maxBytes + _sizeOver)
                {
                    Roll();
                }
                _stream.Write(bytes);
            }
            catch (Exception e)
                when (e is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException
                )
            {
                // Logging it would come back here. The last kind is what .NET throws when the system limits
                // the size of a file.
                Close();
            }
        }
    }

    private void Roll()
    {
        _stream!.Dispose();
        _stream = null;
        try
        {
            // One attempt: the UI thread logs too.
            os.MoveFile(_path!, _path + ".1", TimeSpan.Zero);
            _sizeOver = 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Windows, while another program reads the file: append, and try again later.
            _sizeOver += maxBytes;
        }
        _stream = OpenAppend(_path!);
    }

    /// <summary>Looks for a link at each open: a full file gives its name free.</summary>
    private FileStream OpenAppend(string path) =>
        os.OpenOwnerOnly(
            SafePath.Child(folder, Path.GetFileName(path), os),
            new FileStreamOptions
            {
                Mode = FileMode.Append,
                Access = FileAccess.Write,
                Share = os.SingleWriter,
                BufferSize = 0,
            }
        );

    private void Prune()
    {
        foreach (var path in Directory.EnumerateFiles(folder, "qkeyhold-*.log*"))
        {
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < MaxAge)
            {
                continue;
            }
            try
            {
                // An open that shares nothing fails while a process writes the file.
                os.OpenExisting(path, FileAccess.ReadWrite, FileShare.None).Dispose();
                os.DeleteFile(path, TimeSpan.Zero);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // In use, or not this account's file; the next start tries again.
            }
        }
    }
}
