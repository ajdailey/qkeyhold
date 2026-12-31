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
}
