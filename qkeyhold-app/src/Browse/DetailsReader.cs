using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;

namespace QKeyhold.App.Browse;

/// <summary>Makes the details of an entry, which a file can fill without a limit. Call it on a worker.</summary>
internal static class DetailsReader
{
    /// <summary>The most tags, fields and attachments that show, each on its own.</summary>
    internal const int MostItems = 200;

    /// <summary>Reads the details.</summary>
    /// <param name="list">The list.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="clock">Tells the time.</param>
    /// <param name="cancel">Ends the work.</param>
    /// <returns>Null when the list is out of date.</returns>
    /// <exception cref="ObjectDisposedException">The database was disposed.</exception>
    internal static DetailsForm? Read(
        DatabaseList list,
        EntryItem entry,
        TimeProvider clock,
        CancellationToken cancel
    )
    {
        if (list.Describe(entry, cancel) is not { } details)
        {
            return null;
        }
        using var texts = new EntryTexts(clock);
        var (tags, moreTags) = Tags(entry.Tags);
        var more =
            moreTags
            + Math.Max(details.Fields.Count - MostItems, 0)
            + Math.Max(details.Attachments.Count - MostItems, 0);
        return new DetailsForm
        {
            Title = texts.Line(entry.Title, isHidden: false),
            Icon = StandardIcon.Choose(entry.Icon, StandardIcon.Key),
            UserName = texts.Line(entry.UserName, entry.Hidden.HasFlag(HiddenParts.UserName)),
            HasPassword = details.PasswordField is not null,
            Address = texts.Line(entry.Address, entry.Hidden.HasFlag(HiddenParts.Address)),
            Notes = texts.Notes(details.Notes, details.HidesNotes),
            Tags = tags,
            Expires = texts.Day(entry.Expiry),
            IsExpired = texts.HasPassed(entry.Expiry),
            Fields =
            [
                .. details
                    .Fields.Take(MostItems)
                    .Select(field => new DetailsField(
                        EntryTexts.Name(field.Name.AsSpan()),
                        field.IsProtected
                    )),
            ],
            Attachments =
            [
                .. details
                    .Attachments.Take(MostItems)
                    .Select(attachment => new DetailsAttachment(
                        EntryTexts.Name(attachment.Name.AsSpan()),
                        attachment.Size is { } size ? EntryTexts.Size(size) : ""
                    )),
            ],
            More = more == 0 ? "" : Messages.Format(UiText.DetailsMore, more),
        };
    }

    /// <summary>Splits tags: KeePass separates them by semicolon, KeePassXC by comma.</summary>
    private static (List<ShownText> Shown, int More) Tags(string? tags)
    {
        var shown = new List<ShownText>();
        var more = 0;
        var text = tags.AsSpan();
        foreach (var range in text.SplitAny(";,"))
        {
            var tag = text[range].Trim();
            if (tag.IsEmpty)
            {
                continue;
            }
            if (shown.Count < MostItems)
            {
                shown.Add(EntryTexts.Name(tag));
            }
            else
            {
                more++;
            }
        }
        return (shown, more);
    }
}
