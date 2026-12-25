using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.IO;

/// <summary>
/// Reads a whole file that another program can write or replace at the same moment. It reads twice, and
/// a content counts only when both readings, the length and the time of the file agree.
/// </summary>
/// <remarks>
/// A program that stops in the middle of its write for as long as the whole read takes is not noticed.
/// The caller needs a check of the content against that.
/// </remarks>
/// <param name="path">The full path of the file; a link is followed.</param>
/// <param name="longest">The most bytes it can have, below 2^31 - 57.</param>
/// <param name="os">Tells how to share the file and when to try again.</param>
public sealed class SteadyFile(string path, int longest, OsTraits os)
{
    /// <summary>With <see cref="_pause"/>, a second for a program that holds or writes the file.</summary>
    private const int _tries = 20;

    private const int _chunk = 1 << 18;

    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(50);

    /// <summary>Tells a test about each part that was read; null in the program.</summary>
    internal static AsyncLocal<Action?> PartRead { get; } = new();

    /// <summary>
    /// Reads the file and closes it. Both are tried again while another program holds or changes it.
    /// </summary>
    /// <param name="cancel">Ends the wait and the reading.</param>
    /// <returns>The receiver disposes it.</returns>
    /// <exception cref="InvalidDataException">The file is too long.</exception>
    /// <exception cref="NotAFileException">The path leads to a pipe, a socket or a device.</exception>
    /// <exception cref="FileBusyException">The file did not come to rest.</exception>
    /// <exception cref="IOException">It is missing or cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">It cannot be read.</exception>
    public Task<SteadyContent> ReadAsync(CancellationToken cancel) => ReadAsync(_tries, cancel);

    /// <summary>The same with one try, for a caller that counts its time.</summary>
    /// <param name="cancel">Ends the reading.</param>
    /// <inheritdoc cref="ReadAsync(CancellationToken)" path="/exception"/>
    internal Task<SteadyContent> ReadOnceAsync(CancellationToken cancel) => ReadAsync(1, cancel);

    private async Task<SteadyContent> ReadAsync(int most, CancellationToken cancel)
    {
        var (file, content) = await OpenAsync(Open, most, cancel).ConfigureAwait(false);
        await file.DisposeAsync().ConfigureAwait(false);
        return content;
    }

    /// <summary>
    /// Reads the file and hands it over still open, for a caller that goes on to write it.
    /// </summary>
    /// <param name="open">
    /// Opens the file, best with <see cref="OsTraits.OpenExisting"/>: a pipe can hold up another way to
    /// open it, and a buffer would keep a part of the content.
    /// </param>
    /// <param name="use">Gets the open file and its content; both are disposed afterwards.</param>
    /// <param name="cancel">Ends the wait and the reading.</param>
    /// <inheritdoc cref="ReadAsync(CancellationToken)" path="/exception"/>
    public async Task<T> UseAsync<T>(
        Func<FileStream> open,
        Func<FileStream, SteadyContent, Task<T>> use,
        CancellationToken cancel
    )
    {
        var (file, content) = await OpenAsync(open, _tries, cancel).ConfigureAwait(false);
        await using var _ = file.ConfigureAwait(false);
        using (content)
        {
            return await use(file, content).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Tells whether the path still leads to a file of the same length and time. It is quick, and finds
    /// neither a content of the same length with the time set back nor one that follows at once.
    /// </summary>
    /// <param name="content">What was read before.</param>
    public bool IsUnchanged(SteadyContent content) => Stamp() == (content.Length, content.Written);

    private FileStream Open() => os.OpenExisting(path, FileAccess.Read, os.Reader);

    private async Task<(FileStream File, SteadyContent Content)> OpenAsync(
        Func<FileStream> open,
        int most,
        CancellationToken cancel
    )
    {
        for (var tries = 1; ; tries++)
        {
            FileStream? file = null;
            SteadyContent? content = null;
            try
            {
                // Before it is opened, so that a file put in its place at any later moment shows.
                var before = Stamp();
                file = open();
                // Opening can make the file.
                before ??= Stamp();
                content = await ReadAsync(file, before?.Written ?? default, cancel)
                    .ConfigureAwait(false);
                if (await IsSameAsync(file, before, content, cancel).ConfigureAwait(false))
                {
                    var result = (file, content);
                    (file, content) = (null, null);
                    return result;
                }
                if (tries == most)
                {
                    throw new FileBusyException();
                }
            }
            catch (Exception e) when (tries < most && os.CanBeHeld(e))
            {
                // Held; the next try follows.
            }
            finally
            {
                content?.Dispose();
                if (file is not null)
                {
                    await file.DisposeAsync().ConfigureAwait(false);
                }
            }
            await Task.Delay(_pause, cancel).ConfigureAwait(false);
        }
    }

    private async Task<SteadyContent> ReadAsync(
        FileStream file,
        DateTime written,
        CancellationToken cancel
    )
    {
        if (!file.CanSeek)
        {
            throw new NotAFileException();
        }
        if (file.Length > longest)
        {
            throw new InvalidDataException("The file is too long.");
        }
        // The file can grow meanwhile, and those of a system can report no length.
        var bytes = new SecretBytes(Fit(file.Length + 1));
        try
        {
            var length = 0;
            while (true)
            {
                var room = bytes.Memory[length..];
                var count = await file.ReadAsync(room[..Math.Min(room.Length, _chunk)], cancel)
                    .ConfigureAwait(false);
                PartRead.Value?.Invoke();
                if (count == 0)
                {
                    return new SteadyContent(bytes, length, written);
                }
                length += count;
                if (length > longest)
                {
                    throw new InvalidDataException("The file is too long.");
                }
                if (length == bytes.Length)
                {
                    var larger = new SecretBytes(Fit(2L * length));
                    bytes.Span.CopyTo(larger.Span);
                    bytes.Dispose();
                    bytes = larger;
                }
            }
        }
        catch
        {
            bytes.Dispose();
            throw;
        }
    }

    /// <summary>One byte more than allowed is enough to notice a file that is too long.</summary>
    private int Fit(long length) => (int)Math.Min(length, longest + 1L);

    /// <summary>
    /// Reads the file once more and compares. The time of the last write alone is too coarse, and the
    /// content alone does not show a file that is halfway back to what it was.
    /// </summary>
    private async Task<bool> IsSameAsync(
        FileStream file,
        (long Length, DateTime)? before,
        SteadyContent content,
        CancellationToken cancel
    )
    {
        // Without a stamp nothing tells whether the path still leads to the open file.
        if (before?.Length != content.Length)
        {
            return false;
        }
        file.Seek(0, SeekOrigin.Begin);
        using var again = new SecretBytes(_chunk);
        for (var at = 0; ; )
        {
            var count = await file.ReadAsync(again.Memory, cancel).ConfigureAwait(false);
            PartRead.Value?.Invoke();
            if (count == 0)
            {
                return at == content.Length && before == Stamp();
            }
            if (!content.Memory.Span[at..].StartsWith(again.Span[..count]))
            {
                return false;
            }
            at += count;
        }
    }

    /// <summary>
    /// The length and time of the file the path leads to now, or null when they cannot be read. A program
    /// can have put another file there.
    /// </summary>
    private (long Length, DateTime Written)? Stamp()
    {
        try
        {
            var file = new FileInfo(path);
            if (file.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target)
            {
                file = target;
            }
            return (file.Length, file.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing is there any more, so the caller looks again.
            return null;
        }
    }
}
