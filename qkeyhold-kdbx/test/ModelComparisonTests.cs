using System.Collections;
using System.Reflection;
using System.Text;
using QKeyhold.Kdbx.IO;
using QKeyhold.Kdbx.Model;
using QKeyhold.Kdbx.Tests.Support;

namespace QKeyhold.Kdbx.Tests;

/// <summary>
/// The comparison behind the round trips finds a difference in every property, and the mock document
/// has a value for each, so nothing the writer forgets passes.
/// </summary>
public sealed class ModelComparisonTests
{
    [Fact]
    public void A_difference_in_every_property_is_found()
    {
        using var expected = Open();
        using var actual = Open();
        Assert.Empty(ModelComparison.Differences(expected, actual));

        var planted = new HashSet<string>();
        foreach (var (owner, property) in Parts(actual).ToList())
        {
            var name = ModelComparison.Name(property);
            if (planted.Contains(name) || property.GetValue(owner) is not { } old)
            {
                continue;
            }
            var undo = Plant(actual, owner, property, old);
            if (undo is null)
            {
                continue;
            }
            Assert.Contains(ModelComparison.Differences(expected, actual), place =>
                place.Contains(name, StringComparison.Ordinal)
            );
            // A part that is always there has no difference of its own.
            if (property.GetValue(owner) is not null || CanBeNull(property))
            {
                // Unknown elements keep their order, and their place among known ones says nothing.
                Assert.Equal(
                    name == "UnknownElement.Index",
                    ModelComparison.IsSame(expected, actual)
                );
            }
            undo();
            Assert.Empty(ModelComparison.Differences(expected, actual));
            planted.Add(name);
        }

        Assert.Equal(
            ModelTypes()
                .SelectMany(ModelComparison.Properties)
                .Select(ModelComparison.Name)
                .Distinct()
                .Order(StringComparer.Ordinal),
            planted.Order(StringComparer.Ordinal)
        );
    }

    private static bool CanBeNull(PropertyInfo property) =>
        new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable;

    /// <summary>A null value would hide that the writer leaves the property out.</summary>
    [Fact]
    public void The_mock_document_fills_every_property()
    {
        using var database = Open();
        var filled = Parts(database)
            .Where(part =>
                part.Property.GetValue(part.Owner) switch
                {
                    null => false,
                    ICollection { Count: 0 } => false,
                    _ => true,
                }
            )
            .Select(part => ModelComparison.Name(part.Property));

        Assert.Equal(
            ModelTypes()
                .SelectMany(ModelComparison.Properties)
                .Select(ModelComparison.Name)
                .Distinct()
                .Order(StringComparer.Ordinal),
            filled.Distinct().Order(StringComparer.Ordinal)
        );
    }

    /// <summary>
    /// Unknown content can name an attachment by its number. The numbers are the same here, and the
    /// contents are not.
    /// </summary>
    [Fact]
    public void Another_content_behind_an_unknown_reference_is_found()
    {
        using var expected = WithReference("one");
        using var same = WithReference("one");
        using var other = WithReference("two");
        using var none = WithReference(null);

        Assert.Empty(ModelComparison.Differences(expected, same));
        Assert.Single(ModelComparison.Differences(expected, other));
        Assert.Single(ModelComparison.Differences(expected, none));

        static KdbxDatabase WithReference(string? content)
        {
            var file = MockFile.Version4(MockFile.Wrap("<Mock><Inner Ref=\"0\"/></Mock>"));
            if (content is not null)
            {
                file.InnerFields.Add((3, [0, .. Encoding.UTF8.GetBytes(content)]));
            }
            return MockDocument.Open(file);
        }
    }

    private static KdbxDatabase Open()
    {
        var file = FullDocument.File("<Mock a=\"1\">text<Inner/></Mock>").Plus(77, [1, 2]);
        // Not the mark of the format, so there is a reason to read only.
        file.With(MockFile.End, [1]);
        file.InnerFields.Add((88, [3, 4]));
        return MockDocument.Open(file);
    }

    /// <summary>The types of the model with properties of their own.</summary>
    private static IEnumerable<Type> ModelTypes() =>
        typeof(KdbxDatabase)
            .Assembly.GetExportedTypes()
            .Where(type =>
                type.Namespace == typeof(KdbxDatabase).Namespace
                && type is { IsClass: true, IsAbstract: false }
                && ModelComparison.IsPart(type)
                && !type.IsSubclassOf(typeof(Delegate))
            );

    /// <summary>Every property of every part, as the comparison goes through them.</summary>
    private static IEnumerable<(object Owner, PropertyInfo Property)> Parts(object owner)
    {
        foreach (var property in ModelComparison.Properties(owner.GetType()))
        {
            yield return (owner, property);
            var value = property.GetValue(owner);
            var parts =
                value is IList list ? list.Cast<object>()
                : value is not null ? [value]
                : [];
            foreach (
                var below in parts
                    .Where(part => ModelComparison.IsPart(part.GetType()))
                    .SelectMany(Parts)
            )
            {
                yield return below;
            }
        }
    }

    /// <summary>Changes a property and returns how to undo it, or null where it cannot.</summary>
    private static Action? Plant(
        KdbxDatabase database,
        object owner,
        PropertyInfo property,
        object old
    )
    {
        if (old is IList list)
        {
            if (list.Count == 0)
            {
                return null;
            }
            if (!list.IsFixedSize && !list.IsReadOnly)
            {
                var last = list[^1];
                list.RemoveAt(list.Count - 1);
                return () => list.Add(last);
            }
            var shorter = Array.CreateInstance(list[0]!.GetType(), 0);
            return Set(shorter);
        }
        return Set(
            old switch
            {
                string text => text + "x",
                bool flag => !flag,
                int number => number + 1,
                uint number => number + 1,
                long number => number + 1,
                ulong number => number - 1,
                Guid => Guid.NewGuid(),
                DateTime time => time.AddSeconds(1),
                KdbxInherited.Inherit => KdbxInherited.Yes,
                KdbxInherited => KdbxInherited.Inherit,
                VariantType => VariantType.None,
                byte number => (byte)(number + 1),
                ReadOnlyMemory<byte> bytes => new ReadOnlyMemory<byte>([.. bytes.Span, 1]),
                SecretValue value => Longer(database, value),
                _ => null,
            }
        );

        Action Set(object? value)
        {
            // The parts of a database that a merge replaces have a field of another name.
            if (owner is KdbxDatabase && property.SetMethod is not null)
            {
                property.SetValue(owner, value);
                return () => property.SetValue(owner, old);
            }
            var field = owner
                .GetType()
                .GetField(
                    $"<{property.Name}>k__BackingField",
                    BindingFlags.NonPublic | BindingFlags.Instance
                );
            if (field is null)
            {
                return () => { };
            }
            field.SetValue(owner, value);
            return () => field.SetValue(owner, old);
        }
    }

    private static SecretValue Longer(KdbxDatabase database, SecretValue value)
    {
        using var buffer = new SecretBuffer();
        value.Bytes().CopyTo(buffer.GetSpan(value.Length));
        buffer.Advance(value.Length);
        buffer.GetSpan()[0] = 1;
        buffer.Advance(1);
        return database.Pool.Take(buffer, value.IsProtected);
    }
}
