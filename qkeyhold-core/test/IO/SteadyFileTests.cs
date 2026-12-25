using System.Security.Cryptography;
using System.Text;
using QKeyhold.Core.IO;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.IO;

/// <summary>A file that another program writes or replaces between two parts of our read.</summary>
public sealed class SteadyFileTests : IDisposable
{
    private const int _longest = 1 << 20;

    /// <summary>More than two parts of a read.</summary>
    private static readonly string _whole = new string('a', 600_000) + "end";

    private readonly TemporaryFolder _folder = new();
    private readonly List<byte[]> _made = [];
    private int _opened;

    /// <summary>Runs before the file is opened and returns the file that is opened in its place.</summary>
    private Func<string>? _opening;

    public SteadyFileTests() => SecretBytes.Made.Value = _made.Add;

    private string FilePath => _folder.File("file");

    /// <summary>However a read ended, no buffer of it has anything left.</summary>
    public void Dispose()
    {
        _folder.Dispose();
        Assert.All(_made, bytes => Assert.False(bytes.AsSpan().ContainsAnyExcept((byte)0)));
    }

    /// <summary>The other program cuts the file and writes it again, as an editor does.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(300_000)]
    public async Task A_file_cut_during_the_read_is_read_again(int left)
    {
        Write(_whole);
        SetBack();

        var text = await ReadAsync(() => Write(_whole[..left]), () => Write(_whole));

        Assert.Equal(_whole, text);
        Assert.Equal(2, _opened);
    }

    /// <summary>Same length and time, so only the content shows it.</summary>
    [Fact]
    public async Task A_changed_content_of_the_same_length_and_time_is_noticed()
    {
        Write(_whole);
        var written = File.GetLastWriteTimeUtc(FilePath);
        var changed = _whole.Replace("end", "END", StringComparison.Ordinal);

        // Three parts and the end, then the first part again.
        var text = await ReadAsync(
            () => { },
            () => { },
            () => { },
            () => { },
            () =>
            {
                Write(changed);
                File.SetLastWriteTimeUtc(FilePath, written);
            }
        );

        Assert.Equal(changed, text);
        Assert.Equal(2, _opened);
    }

    /// <summary>
    /// Both readings find the same part of a file that a slow program writes anew. Only its time shows
    /// that it is not at rest.
    /// </summary>
    [Fact]
    public async Task The_same_part_twice_is_not_the_whole_file()
    {
        Write(_whole[..262_144]);
        SetBack();

        // One part and the end, then the same once more.
        var text = await ReadAsync(() => { }, () => { }, () => { }, () => Write(_whole));

        Assert.Equal(_whole, text);
        Assert.Equal(2, _opened);
    }

    [Fact]
    public async Task Another_file_at_the_path_is_read_instead()
    {
        Write(_whole);
        SetBack();
        File.WriteAllText(_folder.File("new"), "new");

        // Windows allows this over a file we share for all, and refuses a plain move.
        var text = await ReadAsync(() => File.Replace(_folder.File("new"), FilePath, null));

        Assert.Equal("new", text);
    }

    /// <summary>The open file stays as it was, which only the path shows.</summary>
    [Fact]
    public async Task A_file_replaced_during_the_open_is_read_again()
    {
        var old = _folder.File("old");
        File.WriteAllText(old, "old");
        Write("old");
        SetBack();
        _opening = () =>
        {
            _opening = null;
            Write("new");
            return old;
        };

        Assert.Equal("new", await ReadAsync());
        Assert.Equal(2, _opened);
    }

    /// <summary>
    /// Nothing is at the path before and after, so neither moment has a stamp. Two missing stamps are not
    /// the same file.
    /// </summary>
    [Fact]
    public async Task A_path_that_leads_nowhere_is_not_at_rest()
    {
        var elsewhere = _folder.File("elsewhere");
        File.WriteAllText(elsewhere, "mock");
        _opening = () => elsewhere;

        await Assert.ThrowsAsync<FileBusyException>(() => ReadAsync());
    }

    [Fact]
    public async Task A_file_that_never_rests_fails_within_the_bound()
    {
        Write(_whole);
        var count = 0;
        SteadyFile.PartRead.Value = () => Write($"{count++}");

        await Assert.ThrowsAsync<FileBusyException>(ReadAsync);

        Assert.Equal(20, _opened);
    }

    [Fact]
    public async Task A_missing_file_fails_at_once()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(ReadAsync);

        Assert.Equal(1, _opened);
    }

    [Fact]
    public async Task A_held_file_is_read_once_it_is_free()
    {
        Write("mock");
        using var holder = new FileStream(
            FilePath,
            FileMode.Open,
            FileAccess.Write,
            FileShare.None
        );
        _opening = () =>
        {
            if (_opened == 3)
            {
                holder.Dispose();
            }
            return FilePath;
        };

        Assert.Equal("mock", await ReadAsync());
        Assert.Equal(3, _opened);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(_longest)]
    public async Task A_file_up_to_the_limit_is_read(int length)
    {
        Write(new string('a', length));

        using var content = await Steady().ReadAsync(CancellationToken.None).Bounded();

        Assert.Equal(length, content.Length);
        Assert.Equal(length, content.OpenRead().Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_longer_file_is_refused_also_when_it_grows(bool grows)
    {
        Write(new string('a', _longest + (grows ? 0 : 1)));

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ReadAsync(() => File.AppendAllText(FilePath, "a"))
        );
    }

    [Fact]
    public async Task A_file_that_grows_is_read_to_its_end()
    {
        Write(_whole);
        SetBack();

        var text = await ReadAsync(() => File.AppendAllText(FilePath, "more"));

        Assert.Equal(_whole + "more", text);
    }

    /// <summary>The buffers are checked by <see cref="Dispose"/>.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    public async Task A_cancel_ends_either_reading(int part)
    {
        Write(_whole);
        using var cancel = new CancellationTokenSource();
        SteadyFile.PartRead.Value = () =>
        {
            if (--part == 0)
            {
                cancel.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Steady().ReadAsync(cancel.Token).Bounded()
        );

        Assert.Contains(_made, bytes => bytes.Length > 600_000);
        // Closed too: Windows would refuse this otherwise.
        File.Delete(FilePath);
    }

    [Fact]
    public async Task An_exception_of_the_caller_closes_and_clears()
    {
        Write(_whole);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Steady()
                .UseAsync<int>(
                    Open,
                    (_, _) => throw new InvalidOperationException("mock"),
                    CancellationToken.None
                )
                .Bounded()
        );

        File.Delete(FilePath);
    }

    [Fact]
    public async Task The_stamp_belongs_to_the_bytes_that_were_read()
    {
        Write(_whole);
        var written = File.GetLastWriteTimeUtc(FilePath);
        var file = Steady();

        using var content = await file.ReadAsync(CancellationToken.None).Bounded();
        var isUnchanged = file.IsUnchanged(content);
        Write("other");

        Assert.True(isUnchanged);
        Assert.False(file.IsUnchanged(content));
        var stamp = content.Stamp(CancellationToken.None);
        Assert.Equal(
            new FileStamp(
                _whole.Length,
                written,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_whole)))
            ),
            stamp
        );
        Assert.True(stamp.HasSameContent(stamp with { Written = default }));
        Assert.False(stamp.HasSameContent(stamp with { Sha256 = "00" }));
        Assert.Throws<OperationCanceledException>(() =>
            content.Stamp(new CancellationToken(canceled: true))
        );
        content.Dispose();
        Assert.Throws<ObjectDisposedException>(() => content.Stamp(CancellationToken.None));
    }

    [Fact]
    public async Task A_link_is_followed_and_its_target_is_watched()
    {
        var link = _folder.File("link");
        Links.ToFile(link, FilePath);
        Write(_whole);
        SetBack();
        var isChanged = false;
        SteadyFile.PartRead.Value = () =>
        {
            if (!isChanged)
            {
                isChanged = true;
                Write("new");
            }
        };

        using var content = await new SteadyFile(link, _longest, OsTraits.Current)
            .ReadAsync(CancellationToken.None)
            .Bounded();

        Assert.Equal("new"u8, content.Memory.Span);
    }

    /// <summary>Runs one step after each part that is read, over all tries.</summary>
    private Task<string> ReadAsync(params Action[] steps)
    {
        var left = new Queue<Action>(steps);
        SteadyFile.PartRead.Value = () =>
        {
            if (left.TryDequeue(out var step))
            {
                step();
            }
        };
        return ReadAsync();
    }

    private Task<string> ReadAsync() =>
        Steady()
            .UseAsync(
                Open,
                (_, content) => Task.FromResult(Encoding.UTF8.GetString(content.Memory.Span)),
                CancellationToken.None
            )
            .Bounded();

    private SteadyFile Steady() => new(FilePath, _longest, OsTraits.Current);

    private FileStream Open()
    {
        _opened++;
        return new FileStream(
            _opening?.Invoke() ?? FilePath,
            FileMode.Open,
            FileAccess.Read,
            OsTraits.Current.Reader,
            bufferSize: 0
        );
    }

    /// <summary>Writes that follow at once can get the same time.</summary>
    private void SetBack() => File.SetLastWriteTimeUtc(FilePath, DateTime.UtcNow.AddDays(-1));

    /// <summary>As a program that asks for no lock, which .NET would do on Linux and macOS.</summary>
    private void Write(string text)
    {
        using var file = new FileStream(
            FilePath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.ReadWrite | FileShare.Delete
        );
        file.Write(Encoding.UTF8.GetBytes(text));
    }
}
