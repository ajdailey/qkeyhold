using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Editing;

/// <summary>What the drafts of an entry and of a group have in common.</summary>
public abstract class ItemDraft : Draft
{
    private protected ItemDraft(KdbxDatabase database, DateTime now)
        : base(database, now) { }

    /// <summary>The times of the draft.</summary>
    private protected abstract KdbxTimes Times { get; }

    /// <summary>When the item expires, or null for never. The part below a second is dropped.</summary>
    public DateTimeOffset? Expiry
    {
        get => Times is { Expires: true, Expiry: { } time } ? time : null;
        set
        {
            var time = value is { } given ? Clock.Seconds(given) : (DateTime?)null;
            var times = Times;
            IsChanged |=
                (times.Expires == true) != time.HasValue || (time ?? times.Expiry) != times.Expiry;
            times.Expires = time.HasValue;
            // The time stays when it is switched off, as the clients keep it.
            times.Expiry = time ?? times.Expiry;
        }
    }

    /// <summary>Checks the number of a standard icon and notes whether it is another one.</summary>
    private protected int? IconNumber(int? value, int? old) =>
        value is < 0 ? throw new EditException(EditError.InvalidValue) : Other(value, old);

    /// <summary>Checks that a custom icon exists and notes whether it is another one.</summary>
    private protected Guid? IconId(Guid? value, Guid? old) =>
        value is null
        || Database.Meta.CustomIcons?.ItemList.Exists(icon => icon.Id == value) == true
            ? Other(value, old)
            : throw new EditException(EditError.NotFound);
}
