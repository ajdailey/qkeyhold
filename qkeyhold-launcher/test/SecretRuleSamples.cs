using Avalonia;
using Avalonia.Controls;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// Code that breaks the rules of <see cref="SecretRules"/> and never runs. <c>Allowed</c> breaks
/// none.
/// </summary>
internal static class SecretRuleSamples
{
    internal static void AllowedLoop(AppBuilder builder, SecureKeyboard keyboard)
    {
        using var use = keyboard.Start(_ => { });
        builder.StartWithClassicDesktopLifetime([]);
    }

    internal static void AllowedLoopWithoutRemoteBus(
        AppBuilder builder,
        SecureKeyboard keyboard,
        OsTraits os
    )
    {
        os.RefuseRemoteBuses();
        using var use = keyboard.Start(_ => { });
        builder.StartWithClassicDesktopLifetime([]);
    }

    internal static void AllowedLoopBeforeRemoteBus(
        AppBuilder builder,
        SecureKeyboard keyboard,
        OsTraits os
    )
    {
        using var use = keyboard.Start(_ => { });
        builder.StartWithClassicDesktopLifetime([]);
        os.RefuseRemoteBuses();
    }

    internal static void AllowedOtherEnd(AppBuilder builder, SecureKeyboard keyboard)
    {
        using var use = keyboard.Start(_ => { });
        new MemoryStream().Dispose();
        builder.StartWithClassicDesktopLifetime([]);
    }

    internal static int AllowedLoopWithCatch(AppBuilder builder, SecureKeyboard keyboard)
    {
        using (var use = keyboard.Start(_ => { }))
        {
            try
            {
                Func<object> lambda = () => use;
                return builder.StartWithClassicDesktopLifetime([lambda().ToString()!]);
            }
            catch (InvalidOperationException)
            {
                return 1;
            }
        }
    }

    internal static void StartsNever(AppBuilder builder) =>
        builder.StartWithClassicDesktopLifetime([]);

    internal static void StartsAfterTheLoop(AppBuilder builder, SecureKeyboard keyboard)
    {
        try
        {
            builder.StartWithClassicDesktopLifetime([]);
        }
        finally
        {
            keyboard.Start(_ => { }).Dispose();
        }
    }

    internal static void EndsBeforeTheLoop(AppBuilder builder, SecureKeyboard keyboard)
    {
        using (keyboard.Start(_ => { }))
        {
            GC.KeepAlive(builder);
        }
        builder.StartWithClassicDesktopLifetime([]);
    }

    internal static void EndsInsideBeforeTheLoop(AppBuilder builder, SecureKeyboard keyboard)
    {
        using var use = keyboard.Start(_ => { });
        use.Dispose();
        builder.StartWithClassicDesktopLifetime([]);
    }

    internal static void EndsInALambdaScope(AppBuilder builder, SecureKeyboard keyboard)
    {
        using var use = keyboard.Start(_ => { });
        Func<object> lambda = () => use;
        GC.KeepAlive(lambda);
        use?.Dispose();
        builder.StartWithClassicDesktopLifetime([]);
    }

    internal static void EndsAsDisposable(AppBuilder builder, SecureKeyboard keyboard)
    {
        using var use = keyboard.Start(_ => { });
        ((IDisposable)use).Dispose();
        builder.StartWithClassicDesktopLifetime([]);
    }

    internal static void EndsOnlyWithoutFailure(AppBuilder builder, SecureKeyboard keyboard)
    {
        var use = keyboard.Start(_ => { });
        builder.StartWithClassicDesktopLifetime([]);
        use.Dispose();
    }

    internal static void EndsSomethingElse(AppBuilder builder, SecureKeyboard keyboard)
    {
        var use = keyboard.Start(_ => { });
        using var other = new MemoryStream();
        builder.StartWithClassicDesktopLifetime([]);
        use.Dispose();
    }

    internal static SecretText CopiesTextBox(TextBox box) => new(box.Text);

    internal static async Task<SecretText> CopiesInAsync(AutoCompleteBox box)
    {
        await Task.Yield();
        return new SecretText(box.Text);
    }

    internal static Func<SecretText> CopiesInLambda(MaskedTextBox box) =>
        () => new SecretText(box.Text);

    internal static SecretText CopiesByProperty(TextBox box) =>
        new(box.GetValue(TextBox.TextProperty));

    internal static SecretText AllowedSecret(TextBox box) => new(stackalloc char[box.CaretIndex]);

    internal static string? AllowedText(TextBox box) => box.Text;

    internal static string MakesByToString(SecretText secret) => secret.Span.ToString();

    internal static string MakesByConstructor(SecretCharacters secret) => new(secret.Span);

    internal static string MakesOfArray(SecretCharacters secret) => new(secret.Array);

    internal static string MakesByConcat(SecretText secret) => string.Concat("mock", secret.Span);

    internal static string MakesByInterpolation(SecretText secret) => $"mock {secret.Span}";

    internal static async Task<string> MakesInAsync(SecretText secret)
    {
        await Task.Yield();
        return secret.Span.ToString();
    }

    internal static Func<string> MakesInLambda(SecretText secret) => () => secret.Span.ToString();

    internal static int AllowedRead(SecretText secret) => secret.Span.Length;

    internal static string AllowedString(ReadOnlySpan<char> text) => text.ToString();
}
