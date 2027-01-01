using QKeyhold.App.I18n;
using QKeyhold.App.View;
using QKeyhold.Core.Databases;

namespace QKeyhold.App.Browse;

/// <summary>Makes the details of an entry, which a file can fill without a limit. Call it on a worker.</summary>
internal static class DetailsReader
{
    /// <summary>The most fields and the most attachments that show.</summary>
    internal const int MostItems = 200;

    /// <summary>The most tags that show. The view lays all of them out at once.</summary>
    internal const int MostTags = 50;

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
            Address = texts.Address(entry.Address, entry.Hidden.HasFlag(HiddenParts.Address)),
            Notes = texts.Notes(details.Notes, details.HidesNotes),
            Tags = tags,
            Expires = texts.Day(entry.Expiry),
            IsExpired = texts.HasPassed(entry.Expiry),
            Fields =
            [
                .. details.Fields.Take(MostItems).Select(field => Field(list, field, cancel)),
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

    private static DetailsField Field(DatabaseList list, FieldItem field, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var name = EntryTexts.Name(field.Name.AsSpan());
        if (field.IsProtected)
        {
            return new DetailsField(name, ShownText.Hidden);
        }
        using var value = EntryFields.Read(list, field);
        return new DetailsField(
            name,
            value is null ? ShownText.Empty : EntryTexts.Value(value.Span)
        );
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
            if (shown.Count < MostTags)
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
