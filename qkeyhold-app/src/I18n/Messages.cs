using System.Globalization;
using System.Resources;

namespace QKeyhold.App.I18n;

/// <summary>Looks up user-facing text.</summary>
public static class Messages
{
    private static readonly ResourceManager _resources = new(
        "QKeyhold.App.I18n.Messages",
        typeof(Messages).Assembly
    );

    /// <summary>Returns the text of an entry.</summary>
    /// <param name="text">The entry.</param>
    /// <exception cref="MissingManifestResourceException">The entry has no text.</exception>
    public static string Get(UiText text) =>
        _resources.GetString(text.ToString(), CultureInfo.CurrentUICulture)
        ?? throw new MissingManifestResourceException($"No text for {text}");

    /// <summary>Returns the text of an entry with its placeholders filled in.</summary>
    /// <param name="text">The entry.</param>
    /// <param name="arguments">The placeholder values, in order.</param>
    public static string Format(UiText text, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, Get(text), arguments);
}
