using QKeyhold.App.I18n;

namespace QKeyhold.App.View;

/// <summary>A question over a part of the window. Its texts are shown as plain text.</summary>
/// <param name="Title">The title.</param>
/// <param name="Accept">The button that sends the answers.</param>
/// <param name="Decline">The button that does not.</param>
public sealed record QuestionForm(string Title, UiText Accept, UiText Decline)
{
    /// <summary>The text under the title, or null.</summary>
    public string? Text { get; init; }

    /// <summary>What <see cref="Quote"/> is, or null.</summary>
    public string? QuoteLabel { get; init; }

    /// <summary>Text to compare or check, set apart from QKeyhold's own, or null.</summary>
    public string? Quote { get; init; }

    /// <summary>The text under the quote, or null.</summary>
    public string? Hint { get; init; }

    /// <summary>What to fill in.</summary>
    public IReadOnlyList<QuestionField> Fields { get; init; } = [];

    /// <summary>True when Enter declines, for a question where a quick answer is a risk.</summary>
    public bool DeclineIsDefault { get; init; }
}

/// <summary>A field of a question.</summary>
/// <param name="Label">The label; <c>_</c> marks the access key.</param>
/// <param name="Secret">True when the text must not show.</param>
public sealed record QuestionField(string Label, bool Secret);
