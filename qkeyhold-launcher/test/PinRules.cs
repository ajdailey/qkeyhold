using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> on who may hold an object in place in memory. It reads
/// calls, types and pinned variables of the compiled code, and is also run on
/// <see cref="PinRuleSamples"/>, which breaks it.
/// </summary>
public sealed class PinRules
{
    private const string _calls =
        @"^System\.(ReadOnly)?Memory`1(<.*>)?::Pin$|^System\.Buffers\.(IPinnable|MemoryHandle|MemoryManager`1(<.*>)?)::";

    private const string _types =
        @"^System\.(Buffers\.(IPinnable|MemoryHandle|MemoryManager`1)|Runtime\.InteropServices\.\w*GCHandle(Type|`1)?)(<.*>)?$";

    private const string _handleCalls =
        @"^System\.Runtime\.InteropServices\.\w*GCHandle(`1<.*>)?::";

    /// <summary>One class, and of all ways only <c>Memory.Pin</c>.</summary>
    [Fact]
    public void One_class_pins_and_with_one_method_only() =>
        Assert.Equal(
            [
                "Kdbx.Xml.PinnedText#.ctor: System.Memory`1<System.Char>::Pin",
                "Kdbx.Xml.PinnedText#Release: System.Buffers.MemoryHandle::Dispose",
                "Kdbx.Xml.PinnedText#_handle: System.Buffers.MemoryHandle",
            ],
            Shipped.All.SelectMany(Pins).Distinct().Order(StringComparer.Ordinal)
        );

    [Fact]
    public void The_rule_finds_every_sample()
    {
        const string prefix = $"Launcher.Tests.{nameof(PinRuleSamples)}#";
        var found = Pins(typeof(PinRuleSamples).Assembly)
            .Where(site => site.StartsWith(prefix, StringComparison.Ordinal))
            .Select(site => site[prefix.Length..site.IndexOf(':', StringComparison.Ordinal)])
            // A variable that lives on over an await; the call that fills it is found by its method.
            .Where(name => !name.StartsWith('<'))
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            typeof(PinRuleSamples)
                .GetMembers(Shipped.Declared)
                .Select(member => member.Name)
                .Where(name => name.StartsWith("Pins", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            found
        );
    }

    /// <summary>Names each place and what it uses, as <c>Type#Member: What</c>.</summary>
    private static List<string> Pins(Assembly assembly)
    {
        var sites = CompiledCode
            .Calls(assembly)
            .Where(call => Regex.IsMatch(call.Target, _calls + "|" + _handleCalls))
            .Select(call => $"{call.Site}: {call.Target}")
            .ToList();
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        foreach (var type in module.GetTypes())
        {
            sites.AddRange(
                type.Interfaces.Select(each => each.InterfaceType)
                    .Append(type.BaseType)
                    .Where(IsPin)
                    .Select(each => $"{CompiledCode.SiteOf(type)}: {each!.FullName}")
            );
            sites.AddRange(
                type.Fields.Where(field => IsPin(field.FieldType))
                    .Select(field =>
                        $"{Before(CompiledCode.SiteOf(type))}#{field.Name}: {field.FieldType.FullName}"
                    )
            );
            foreach (var method in type.Methods)
            {
                sites.AddRange(
                    method
                        .Parameters.Select(each => each.ParameterType)
                        .Append(method.ReturnType)
                        .Concat(method.Body?.Variables.Select(each => each.VariableType) ?? [])
                        // The compiler makes a pinned variable of each "fixed".
                        .Where(each => IsPin(each) || each.IsPinned)
                        .Select(each => $"{CompiledCode.SiteOf(method)}: {each.FullName}")
                );
            }
        }
        return sites;
    }

    private static string Before(string site) =>
        site[..site.IndexOf('#', StringComparison.Ordinal)];

    private static bool IsPin(TypeReference? type) =>
        type is not null
        && Regex.IsMatch((type is ByReferenceType by ? by.ElementType : type).FullName, _types);
}
