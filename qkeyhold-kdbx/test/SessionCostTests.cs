using QKeyhold.Core.Databases;
using QKeyhold.Core.Security;
using QKeyhold.Core.Storage;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>What the key derivation of a new key may cost.</summary>
public sealed class SessionCostTests : SessionTest
{
    /// <summary>Without the limit the system could end the program for lack of memory.</summary>
    [Fact]
    public async Task A_new_cost_has_the_limits_of_a_file()
    {
        var tooHigh = new KeyDerivationCost(
            KeyDerivationFunction.Argon2id,
            1,
            (1UL << 30) + 1024,
            1
        );
        var refused = new KeyChangeResult.OverLimit(tooHigh, KeyDerivationLimits.Default);
        using var password = new SecretText(Fixture.Password);
        Writer.BeforeKey = () => Assert.Fail("A key was derived.");
        Assert.Equal(
            new CreateResult.NoKey(refused),
            await DatabaseSession.CreateAsync(
                Services,
                Store.Refer(FilePath, Folder.Path),
                New with
                {
                    Header = New.Header with { KeyDerivation = tooHigh },
                },
                password,
                null,
                Cancel
            )
        );
        Assert.False(File.Exists(FilePath));
        Writer.BeforeKey = null;
        await CreateAsync();
        var file = File.ReadAllBytes(FilePath);
        using var session = await OpenAsync();
        Writer.BeforeKey = () => Assert.Fail("A key was derived.");

        Assert.Equal(
            refused,
            await session.ChangeCostAsync(password, null, tooHigh, false, Cancel)
        );
        Assert.Equal(refused, await session.ChangeKeyAsync(password, null, tooHigh, false, Cancel));

        Assert.Equal(file, File.ReadAllBytes(FilePath));
    }

    /// <summary>The user accepted the cost when the file was opened.</summary>
    [Fact]
    public async Task A_password_can_change_at_a_cost_above_the_limits()
    {
        // The cheapest one there is: too many lanes.
        var cost = new KeyDerivationCost(KeyDerivationFunction.Argon2id, 1, 65 * 8192, 65);
        Assert.False(KeyDerivationLimits.Default.Allow(cost));
        using var database = Mock.New();
        using (var key = Saved.Key(cost))
        {
            File.WriteAllBytes(FilePath, Saved.Write(database, key).File);
        }
        using var password = new SecretText(Fixture.Password);
        using var other = new SecretText(Other);
        using var session = Assert
            .IsType<SessionResult.Opened>(
                await DatabaseSession.OpenAsync(
                    Services,
                    Store.Refer(FilePath, Folder.Path),
                    password,
                    null,
                    KeyDerivationLimits.Default with
                    {
                        Lanes = 65,
                    },
                    Cancel
                )
            )
            .Session;

        foreach (var given in (KeyDerivationCost?[])[null, cost])
        {
            var result = await session.ChangeKeyAsync(other, null, given, false, Cancel);
            Assert.IsType<SaveResult.Saved>(Assert.IsType<KeyChangeResult.Done>(result).Save);
        }

        Assert.Equal(cost, session.Database.Header.KeyDerivation);
    }
}
