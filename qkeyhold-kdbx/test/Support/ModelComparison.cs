using System.Collections;
using System.Globalization;
using System.Reflection;
using QKeyhold.Kdbx.Model;

namespace QKeyhold.Kdbx.Tests.Support;

/// <summary>
/// Compares two databases by every public property of the model, so that a new one cannot be
/// forgotten. <c>ModelComparisonTests</c> plants a difference in each.
/// </summary>
internal static class ModelComparison
{
    /// <summary>What a save changes on purpose. The conversion of KDBX 3.1 changes the header too.</summary>
    internal static IReadOnlySet<string> Exceptions { get; } =
        new HashSet<string>
        {
            "KdbxDatabase.Header",
            // The time in the settings, which is compared.
            "KdbxDatabase.KeyChanged",
            "KdbxDatabase.Revision",
            // Counted from the lists, which are compared.
            "KdbxDatabase.Contents",
            "KdbxDatabase.InnerCipher",
            // By number. The comparison follows the attachments of the entries to their contents.
            "KdbxDatabase.Attachments",
            "KdbxAttachment.Reference",
            "KdbxHeader.Summary",
            "KdbxMeta.Generator",
        };

    /// <summary>Returns the places that differ, without the values.</summary>
    internal static IReadOnlyList<string> Differences(KdbxDatabase expected, KdbxDatabase actual)
    {
        var found = new List<string>();
        new Pair(expected, actual, found).Compare("", expected, actual);
        // What a save compares with finds no difference where there is none.
        if (found.Count == 0 && !IsSame(expected, actual))
        {
            found.Add(nameof(KdbxDatabase.HasSameContent));
        }
        return found;
    }

    /// <summary>Compares two databases as a save does.</summary>
    internal static bool IsSame(KdbxDatabase expected, KdbxDatabase actual) =>
        expected.HasSameContent(actual, TestContext.Current.CancellationToken);

    /// <summary>Compares a part of one database with a part of another.</summary>
    internal static IReadOnlyList<string> Differences(
        KdbxDatabase from,
        KdbxDatabase to,
        KdbxNode expected,
        KdbxNode actual
    )
    {
        var found = new List<string>();
        new Pair(from, to, found).Compare("", expected, actual);
        return found;
    }

    /// <summary>The properties the comparison reads of a type.</summary>
    internal static IEnumerable<PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => !Exceptions.Contains($"{Name(property)}"));

    /// <summary>The type and the name of a property.</summary>
    internal static string Name(PropertyInfo property) =>
        $"{property.DeclaringType!.Name}.{property.Name}";

    /// <summary>Whether the comparison goes into the properties of a type.</summary>
    internal static bool IsPart(Type type) =>
        type.Assembly == typeof(KdbxDatabase).Assembly
        && !type.IsEnum
        && type != typeof(SecretValue);

    /// <summary>The two databases, whose unknown content can name attachments by number.</summary>
    private sealed class Pair(KdbxDatabase from, KdbxDatabase to, List<string> found)
    {
        internal void Compare(string place, object? expected, object? actual)
        {
            // The list type says nothing: an empty one may be an array.
            var isSameType =
                expected?.GetType() == actual?.GetType() || (expected is IList && actual is IList);
            if (expected is null || actual is null || !isSameType)
            {
                if (expected is not null || actual is not null)
                {
                    found.Add(place);
                }
                return;
            }
            switch (expected)
            {
                case SecretValue value:
                    var other = (SecretValue)actual;
                    if (
                        value.IsProtected != other.IsProtected
                        || !value.Bytes().AsSpan().SequenceEqual(other.Bytes())
                    )
                    {
                        found.Add(place);
                    }
                    break;
                case ReadOnlyMemory<byte> bytes:
                    if (!bytes.Span.SequenceEqual(((ReadOnlyMemory<byte>)actual).Span))
                    {
                        found.Add(place);
                    }
                    break;
                case IList list:
                    var others = (IList)actual;
                    if (list.Count != others.Count)
                    {
                        found.Add(place);
                        return;
                    }
                    for (var i = 0; i < list.Count; i++)
                    {
                        Compare($"{place}[{i}]", list[i], others[i]);
                    }
                    break;
                case AttributeText { Name: "Ref" } reference:
                    // The number can change, what it stands for not.
                    Compare(place, Target(from, reference), Target(to, (AttributeText)actual));
                    break;
                case var _ when IsPart(expected.GetType()):
                    foreach (var property in Properties(expected.GetType()))
                    {
                        Compare(
                            $"{place}/{Name(property)}",
                            property.GetValue(expected),
                            property.GetValue(actual)
                        );
                    }
                    break;
                default:
                    if (!expected.Equals(actual))
                    {
                        found.Add(place);
                    }
                    break;
            }
        }

        private static object Target(KdbxDatabase database, AttributeText reference) =>
            int.TryParse(reference.Value, CultureInfo.InvariantCulture, out var number)
            && database.Attachments.TryGetValue(number, out var content)
                ? content
                : reference.Value;
    }
}
