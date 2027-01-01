using Microsoft.Extensions.Logging.Abstractions;
using QKeyhold.Core.Storage;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Storage;

/// <summary>Places of databases as text, for the recent files.</summary>
public sealed class DatabasePlacesTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private readonly LocalStore _places;

    public DatabasePlacesTests()
    {
        var os = OsTraits.Current;
        _places = new LocalStore(
            new DatabaseBackups(
                new BackupSettings(_folder.File("backups"), 5, false),
                os,
                NullLogger.Instance
            ),
            os,
            NullLogger.Instance
        );
    }

    public void Dispose() => _folder.Dispose();

    /// <summary>Nothing looks whether it is there: the place can be on a computer that is away.</summary>
    [Fact]
    public void A_place_comes_back_from_its_text_also_when_nothing_is_there()
    {
        var path = _folder.File("missing", "mock.kdbx");

        var database = _places.Refer(path)!;

        Assert.Equal("mock.kdbx", database.Name);
        Assert.Equal(path, _places.AddressText(database));
        Assert.Equal(_folder.File("missing"), _places.FolderNameOf(database));
    }

    [Theory]
    [InlineData("")]
    [InlineData("mock.kdbx")]
    [InlineData("../mock.kdbx")]
    public void A_text_that_is_no_full_path_is_no_place(string address) =>
        Assert.Null(_places.Refer(address));

    [Fact]
    public void A_text_no_file_system_takes_is_no_place() =>
        Assert.Null(_places.Refer(_folder.File("a\0b")));

    [Theory]
    [InlineData(@"\\.\C:\mock.kdbx")]
    [InlineData(@"\\?\C:\mock.kdbx")]
    [InlineData(@"C:\mock.kdbx:stream")]
    [InlineData(@"C:\NUL\mock.kdbx")]
    public void A_device_or_a_stream_is_no_place_on_Windows(string address)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has such paths.");
        Assert.Null(_places.Refer(address));
    }
}
