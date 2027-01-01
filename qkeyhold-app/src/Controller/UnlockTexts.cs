using System.Globalization;
using QKeyhold.App.Browse;
using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;
using QKeyhold.Core.Storage;

namespace QKeyhold.App.Controller;

/// <summary>Says why a database did not open or cannot be changed, and what the user can do.</summary>
internal static class UnlockTexts
{
    /// <summary>The text for a try that failed.</summary>
    /// <param name="result">Anything but an open database and a cost over the limit.</param>
    /// <param name="hadPassword">Whether there was a password.</param>
    /// <param name="hadKeyFile">Whether there was a key file.</param>
    internal static string Failure(SessionResult result, bool hadPassword, bool hadKeyFile) =>
        result switch
        {
            SessionResult.NotLoaded(var error) => Load(error),
            SessionResult.NoKeyFile => Messages.Format(
                UiText.OpenNoKeyFile,
                EntryTexts.Size(DatabaseSession.LongestKeyFile)
            ),
            SessionResult.NotOpened(OpenResult.Refused(var error)) => Messages.Get(
                Open(error, hadPassword, hadKeyFile)
            ),
            _ => Messages.Get(UiText.OpenFailed),
        };

    /// <summary>The question before an opening that costs more than usual.</summary>
    /// <param name="cost">What the file asks for.</param>
    internal static QuestionForm Cost(KeyDerivationCost cost) =>
        new(Messages.Get(UiText.CostTitle), UiText.ButtonGoOn, UiText.ButtonCancel)
        {
            Text =
                cost.Function == KeyDerivationFunction.AesKdf
                    ? Messages.Format(UiText.CostAesKdf, Number(cost.Passes))
                    : Messages.Format(
                        UiText.CostArgon2,
                        EntryTexts.Size((long)Math.Min(cost.Memory, long.MaxValue / 2)),
                        Number(cost.Passes)
                    ),
            Hint = Messages.Get(UiText.CostHint),
            DeclineIsDefault = true,
        };

    /// <summary>Why a database is open for reading only, or null when it can be changed.</summary>
    /// <param name="reasons">The reasons.</param>
    internal static string? ReadOnly(IReadOnlyList<ReadOnlyReason> reasons) =>
        reasons.Count == 0
            ? null
            : string.Join(
                Environment.NewLine,
                reasons.Select(ReadOnly).Distinct().Order().Select(Messages.Get)
            );

    private static UiText ReadOnly(ReadOnlyReason reason) =>
        reason switch
        {
            ReadOnlyReason.NewerVersion => UiText.ReadOnlyNewer,
            ReadOnlyReason.UnreadableValue
            or ReadOnlyReason.MissingContent
            or ReadOnlyReason.TrailingData => UiText.ReadOnlyFlawed,
            _ => UiText.ReadOnlyUnknown,
        };

    private static string Load(LoadError error) =>
        error switch
        {
            LoadError.Missing => Messages.Get(UiText.LoadMissing),
            LoadError.NotAFile => Messages.Get(UiText.LoadNotAFile),
            LoadError.TooLarge => Messages.Format(
                UiText.LoadTooLarge,
                EntryTexts.Size(LocalStore.Longest)
            ),
            LoadError.Busy => Messages.Get(UiText.LoadBusy),
            LoadError.NoAccess => Messages.Get(UiText.LoadNoAccess),
            _ => Messages.Get(UiText.LoadUnreadable),
        };

    private static UiText Open(DatabaseError error, bool hadPassword, bool hadKeyFile) =>
        error switch
        {
            DatabaseError.NotADatabase => UiText.OpenNotADatabase,
            DatabaseError.OlderFormat => UiText.OpenOlderFormat,
            DatabaseError.UnsupportedVersion
            or DatabaseError.UnsupportedCipher
            or DatabaseError.UnsupportedCompression
            or DatabaseError.UnsupportedKeyDerivation
            or DatabaseError.UnsupportedInnerCipher => UiText.OpenUnsupported,
            DatabaseError.DamagedHeader
            or DatabaseError.DamagedContent
            or DatabaseError.Truncated => UiText.OpenDamaged,
            DatabaseError.InvalidContent => UiText.OpenInvalid,
            DatabaseError.WrongKey or DatabaseError.NoCredentials => !hadKeyFile
                ? UiText.OpenWrongPassword
            : hadPassword ? UiText.OpenWrongKey
            : UiText.OpenWrongKeyFile,
            DatabaseError.WrongKeyOrDamaged => UiText.OpenWrongKeyOrDamaged,
            DatabaseError.TooLarge => UiText.OpenTooLarge,
            DatabaseError.NotEnoughMemory => UiText.OpenNoMemory,
            DatabaseError.DamagedKeyFile => UiText.OpenDamagedKeyFile,
            DatabaseError.KeyFileTooLarge => UiText.OpenKeyFileTooLarge,
            DatabaseError.UnpairedSurrogate => UiText.OpenHalfCharacter,
            _ => UiText.OpenFailed,
        };

    private static string Number(ulong number) => number.ToString("N0", CultureInfo.CurrentCulture);
}
