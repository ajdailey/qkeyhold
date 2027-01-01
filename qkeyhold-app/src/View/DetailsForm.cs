namespace QKeyhold.App.View;

/// <summary>What the details of an entry show. It holds no password and no protected value.</summary>
public sealed class DetailsForm
{
    /// <summary>The title.</summary>
    public required ShownText Title { get; init; }

    /// <summary>The number of the standard icon.</summary>
    public required int Icon { get; init; }

    /// <summary>The user name.</summary>
    public required ShownText UserName { get; init; }

    /// <summary>Whether to show <see cref="ShownText.Hidden"/> as the password.</summary>
    public required bool HasPassword { get; init; }

    /// <summary>The whole address. Nothing opens it: it can name a program.</summary>
    public required ShownText Address { get; init; }

    /// <summary>The notes, with their line ends.</summary>
    public required ShownText Notes { get; init; }

    /// <summary>The tags.</summary>
    public required IReadOnlyList<ShownText> Tags { get; init; }

    /// <summary>The day it expires, or empty for never.</summary>
    public required string Expires { get; init; }

    /// <summary>Whether that day has passed.</summary>
    public required bool IsExpired { get; init; }

    /// <summary>The fields besides those above.</summary>
    public required IReadOnlyList<DetailsField> Fields { get; init; }

    /// <summary>The attachments.</summary>
    public required IReadOnlyList<DetailsAttachment> Attachments { get; init; }

    /// <summary>A line for tags, fields and attachments that are left out, or empty.</summary>
    public required string More { get; init; }

    /// <summary>Never the texts.</summary>
    public override string ToString() => "(details)";
}

/// <summary>A field besides the standard ones.</summary>
/// <param name="Name">The name.</param>
/// <param name="Value"><see cref="ShownText.Hidden"/> when the file asks to hide it.</param>
public sealed record DetailsField(ShownText Name, ShownText Value);

/// <summary>An attachment without its content.</summary>
/// <param name="Name">The file name.</param>
/// <param name="Size">Its size with the unit, or empty when the content is missing.</param>
public sealed record DetailsAttachment(ShownText Name, string Size);
