using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// A key file and nothing typed: no password, or an empty one. Each call of the reader is a key derivation at
/// most.
/// </summary>
public sealed class EmptyPasswordTests : SessionTest
{
    private static readonly byte[] _key = MockFile.Repeat(7, 32);

    private int _tries;

    public EmptyPasswordTests()
    {
        Reader.Before = () =>
        {
            _tries++;
            return null;
        };
        File.WriteAllBytes(KeyPath, _key);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public async Task A_database_with_an_empty_password_or_none_opens(bool isEmpty, int tries)
    {
        await CreateWithKeyFileAsync(isEmpty);

        using var session = Assert.IsType<SessionResult.Opened>(await OpenUntypedAsync()).Session;

        Assert.Equal(tries, _tries);
    }

    [Fact]
    public async Task A_database_of_KDBX_3_1_with_an_empty_password_opens()
    {
        File.WriteAllBytes(FilePath, Version3(_key));

        using var session = Assert.IsType<SessionResult.Opened>(await OpenUntypedAsync()).Session;

        Assert.Equal(2, _tries);
    }

    [Theory]
    [InlineData(4, DatabaseError.WrongKey)]
    [InlineData(3, DatabaseError.WrongKeyOrDamaged)]
    public async Task Another_key_file_is_a_wrong_key_after_both(int major, DatabaseError expected)
    {
        if (major == 3)
        {
            File.WriteAllBytes(FilePath, Version3(MockFile.Repeat(8, 32)));
        }
        else
        {
            await CreateAsync();
            _tries = 0;
        }

        Assert.Equal(expected, await RefusedAsync());
        Assert.Equal(2, _tries);
    }

    /// <summary>The first key fits, or the damage shows before any key does.</summary>
    [Theory]
    [InlineData(-40, DatabaseError.DamagedContent)]
    [InlineData(60, DatabaseError.DamagedHeader)]
    public async Task A_damaged_file_starts_no_second_try(int place, DatabaseError expected)
    {
        await CreateWithKeyFileAsync(isEmpty: false);
        var file = File.ReadAllBytes(FilePath);
        file[place < 0 ? file.Length + place : place] ^= 1;
        File.WriteAllBytes(FilePath, file);

        Assert.Equal(expected, await RefusedAsync());
        Assert.Equal(1, _tries);
    }

    [Fact]
    public async Task A_cut_file_or_another_one_starts_no_second_try()
    {
        await CreateWithKeyFileAsync(isEmpty: false);
        File.WriteAllBytes(FilePath, File.ReadAllBytes(FilePath)[..100]);
        Assert.Equal(DatabaseError.Truncated, await RefusedAsync());
        File.WriteAllBytes(FilePath, _key);
        Assert.Equal(DatabaseError.NotADatabase, await RefusedAsync());

        Assert.Equal(2, _tries);
    }

    [Fact]
    public async Task A_cost_above_the_limit_starts_no_second_try()
    {
        await CreateWithKeyFileAsync(isEmpty: true);

        var result = await OpenUntypedAsync(KeyDerivationLimits.Default with { Rounds = 0 });

        Assert.IsType<OpenResult.OverLimit>(Assert.IsType<SessionResult.NotOpened>(result).Result);
        Assert.Equal(1, _tries);
    }

    [Fact]
    public async Task A_key_file_that_cannot_be_read_starts_no_try()
    {
        await CreateWithKeyFileAsync(isEmpty: true);
        File.Delete(KeyPath);

        Assert.IsType<SessionResult.NoKeyFile>(await OpenUntypedAsync());
        Assert.Equal(0, _tries);
    }

    [Fact]
    public async Task What_was_typed_is_tried_once()
    {
        await CreateWithKeyFileAsync(isEmpty: true);

        Assert.Equal(DatabaseError.WrongKey, await RefusalAsync(Other, KeyFile()));
        Assert.Equal(1, _tries);
    }

    [Fact]
    public async Task Without_a_key_file_nothing_more_is_tried()
    {
        await CreateAsync();
        _tries = 0;

        Assert.Equal(
            new SessionResult.NotOpened(new OpenResult.Refused(DatabaseError.NoCredentials)),
            await DatabaseSession.OpenAsync(
                Services,
                Store.Refer(FilePath, Folder.Path),
                null,
                null,
                KeyDerivationLimits.Default,
                Cancel
            )
        );
        Assert.Equal(1, _tries);
    }

    private async Task CreateWithKeyFileAsync(bool isEmpty)
    {
        using var password = isEmpty ? new SecretText([]) : null;
        Assert
            .IsType<CreateResult.Created>(await TryCreateAsync(password, KeyFile()))
            .Session.Dispose();
        _tries = 0;
    }

    private Task<SessionResult> OpenUntypedAsync(KeyDerivationLimits? limits = null) =>
        DatabaseSession.OpenAsync(
            Services,
            Store.Refer(FilePath, Folder.Path),
            null,
            KeyFile(),
            limits ?? KeyDerivationLimits.Default,
            Cancel
        );

    private async Task<DatabaseError> RefusedAsync() =>
        Assert
            .IsType<OpenResult.Refused>(
                Assert.IsType<SessionResult.NotOpened>(await OpenUntypedAsync()).Result
            )
            .Error;

    private static byte[] Version3(byte[] keyFile) =>
        new MockFile
        {
            Major = 3,
            Minor = 1,
            Password = "",
            KeyFile = keyFile,
            Document = MockFile.Wrap("", "<HeaderHash>{hash}</HeaderHash>"),
        }
            .WithFields3()
            .Build();
}
