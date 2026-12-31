using System.Reflection;
using Mono.Cecil;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> on tables of UUIDs and times: whoever made a file chose
/// them, so each table takes a comparer, or a key with a hash code of its own. It reads the compiled code,
/// and is also run on <see cref="IdTableSamples"/>, which breaks it.
/// </summary>
public sealed class IdTableRules
{
    private static readonly string[] _tables = ["Dictionary`2", "HashSet`1"];

    /// <summary>What makes a table of keys inside; the last type argument but for a dictionary is the key.</summary>
    private static readonly string[] _queries =
    [
        "Distinct",
        "Except",
        "Intersect",
        "Union",
        "ToHashSet",
        "GroupBy",
        "ToDictionary",
        "ToLookup",
    ];

    [Fact]
    public void A_table_of_uuids_or_times_has_its_own_hash_code() =>
        Assert.Empty(Tables(Shipped.Kdbx));

    [Fact]
    public void The_rule_finds_every_sample() =>
        Assert.Equal(
            ["InRecord", "InTuple", "Query", "Set", "Table", "Times"],
            Tables(typeof(IdTableSamples).Assembly)
                .Where(site => site.Contains(nameof(IdTableRules), StringComparison.Ordinal))
                .Select(site => site[(site.IndexOf('#', StringComparison.Ordinal) + 1)..])
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    private static List<string> Tables(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. module
                .GetTypes()
                .SelectMany(type => type.Methods)
                .Where(method =>
                    method.HasBody
                    && method.Body.Instructions.Any(each =>
                        each.Operand is MethodReference target && IsTable(target)
                    )
                )
                .Select(CompiledCode.SiteOf),
        ];
    }

    private static bool IsTable(MethodReference target)
    {
        var key = target switch
        {
            { Name: ".ctor", DeclaringType: GenericInstanceType type }
                when _tables.Contains(type.ElementType.Name) => type.GenericArguments[0],
            GenericInstanceMethod { DeclaringType.FullName: "System.Linq.Enumerable" } query
                when _queries.Contains(query.Name) => query.GenericArguments[
                query.GenericArguments.Count > 1 ? 1 : 0
            ],
            _ => null,
        };
        return key is not null
            && IsChosen(key)
            && !target.Parameters.Any(each =>
                each.ParameterType.Name.StartsWith("IEqualityComparer", StringComparison.Ordinal)
            );
    }

    /// <summary>Whether a file chooses the hash code: a UUID or a time, also inside a structure.</summary>
    private static bool IsChosen(TypeReference type)
    {
        if (type.FullName is "System.Guid" or "System.DateTime")
        {
            return true;
        }
        if (type is GenericInstanceType { IsValueType: true } generic)
        {
            return generic.GenericArguments.Any(IsChosen);
        }
        return type is TypeDefinition { IsValueType: true, IsEnum: false, IsPrimitive: false } own
            && !own.Methods.Any(method =>
                method.Name == "GetHashCode"
                && !method.CustomAttributes.Any(each =>
                    each.AttributeType.Name == "CompilerGeneratedAttribute"
                )
            )
            && own.Fields.Any(field => !field.IsStatic && IsChosen(field.FieldType));
    }

    /// <summary>Code that breaks the rule and never runs.</summary>
    private static class IdTableSamples
    {
        internal static Dictionary<Guid, int> Table() => [];

        internal static Dictionary<(Guid, int), int> InTuple() => [];

        internal static HashSet<Guid> Set(Guid id) => [id];

        internal static ILookup<DateTime?, string> Times(IEnumerable<string> texts) =>
            texts.ToLookup(_ => (DateTime?)null);

        internal static HashSet<Record> InRecord() => [];

        internal static HashSet<OwnCode> AllowedInRecord() => [];

        internal static IEnumerable<Guid> Query(IEnumerable<Guid> ids) => ids.Except([Guid.Empty]);

        internal static HashSet<Guid> Allowed(IEnumerable<Guid> ids) =>
            ids.ToHashSet(EqualityComparer<Guid>.Create((one, other) => one == other, _ => 0));

        internal readonly record struct Record(int Number, DateTime? Time);

        internal readonly record struct OwnCode(DateTime? Time)
        {
            public override int GetHashCode() => HashCode.Combine(Time);
        }
    }
}
