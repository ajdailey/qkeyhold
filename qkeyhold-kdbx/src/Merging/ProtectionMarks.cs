using QKeyhold.Kdbx.Editing;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Merging;

/// <summary>
/// Compares and joins the marks that protect fields. Those of attachments and custom data are left out:
/// clients set them by their own rules.
/// </summary>
internal static class ProtectionMarks
{
    /// <summary>Tells for each of two versions whether it lacks a mark that the other has.</summary>
    internal static (bool OpenLacks, bool OtherLacks) Differences(KdbxEntry open, KdbxEntry other)
    {
        var (openLacks, otherLacks) = (false, false);
        foreach (var (one, two) in Pairs(open, other))
        {
            openLacks |= !one.IsProtected && two.IsProtected;
            otherLacks |= one.IsProtected && !two.IsProtected;
        }
        return (openLacks, otherLacks);
    }

    /// <summary>Gives an entry of the result the marks of both versions, which have the same fields.</summary>
    /// <param name="node">The entry, which can be the object of the open database.</param>
    /// <param name="open">It in the open database.</param>
    /// <param name="other">It in the other version.</param>
    internal static KdbxEntry Join(KdbxEntry node, KdbxEntry open, KdbxEntry other)
    {
        if (node == open)
        {
            node = new KdbxEntry { History = open.History };
            ModelCopy.Copy(open, node);
        }
        var marked = Pairs(open, other)
            .Where(pair => pair.One.IsProtected || pair.Two.IsProtected)
            .SelectMany(pair => (SecretValue[])[pair.One, pair.Two])
            .ToHashSet();
        foreach (var field in node.FieldList)
        {
            if (field.Value is { IsProtected: false } value && marked.Contains(value))
            {
                field.Value = value.Protected();
            }
        }
        return node;
    }

    /// <summary>The values of the fields that both have: the first of each name, and so on.</summary>
    private static IEnumerable<(SecretValue One, SecretValue Two)> Pairs(
        KdbxEntry open,
        KdbxEntry other
    )
    {
        var second = other.FieldList.ToLookup(field => field.Key);
        foreach (var name in open.FieldList.ToLookup(field => field.Key))
        {
            foreach (var (one, two) in name.Zip(second[name.Key]))
            {
                if (one.Value is { Length: > 0 } first && two.Value is { Length: > 0 } last)
                {
                    yield return (first, last);
                }
            }
        }
    }
}
