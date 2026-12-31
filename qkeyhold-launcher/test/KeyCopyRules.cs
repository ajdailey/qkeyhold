using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> on copies of a key in <c>qkeyhold-crypto</c>. An array
/// that is not one of <c>SecretWords</c> is neither pinned nor cleared, and the tests on clearing do not
/// see it. The rule reads the compiled code, <c>async</c> bodies included, and is also run on
/// <see cref="KeyCopyRuleSamples"/>, which breaks it.
/// </summary>
public sealed class KeyCopyRules
{
    private const string _home = "Crypto.SecretWords#";

    /// <summary>What an array outside of that class may hold; none of it is a number.</summary>
    private const string _harmless = @"^QKeyhold\.Crypto\.(SecretWords|LaneCrew/Helper)$";

    /// <summary>Types of .NET that keep numbers in an array of their own.</summary>
    private const string _collections =
        @"^System\.(Collections\.|IO\.\w+Stream::|Buffers\.(ArrayPool|MemoryPool|ArrayBufferWriter))";

    private const string _harmlessCollection =
        @"^System\.Collections\.Generic\.List`1(/Enumerator)?<QKeyhold\.Crypto\.SecretWords>::";

    [Fact]
    public void Only_the_type_for_secrets_makes_arrays() =>
        Assert.All(Copies(Shipped.Crypto), site =>
            Assert.StartsWith(_home, site, StringComparison.Ordinal)
        );

    /// <summary>The rule would pass if it saw nothing.</summary>
    [Fact]
    public void The_rule_sees_the_type_for_secrets() =>
        Assert.Contains($"{_home}.ctor", Copies(Shipped.Crypto));

    [Fact]
    public void The_rule_finds_every_sample() =>
        Assert.Equal(
            typeof(KeyCopyRuleSamples)
                .GetMembers(Shipped.Declared)
                .Select(member => member.Name)
                .Where(name => name.StartsWith("Copies", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            Copies(typeof(KeyCopyRuleSamples).Assembly)
                .Where(site =>
                    site.Contains($".{nameof(KeyCopyRuleSamples)}#", StringComparison.Ordinal)
                )
                .Select(site => site[(site.IndexOf('#', StringComparison.Ordinal) + 1)..])
                .Order(StringComparer.Ordinal)
        );

    private static List<string> Copies(Assembly assembly)
    {
        var calls = CompiledCode
            .Calls(assembly)
            .Where(call => !call.IsOwn && (GivesArray(call) || KeepsNumbers(call.Target)))
            .Select(call => call.Site);
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        var types = module.GetTypes().ToList();
        var made = types
            .SelectMany(type => type.Methods)
            .Where(method =>
                method.HasBody
                && method.Body.Instructions.Any(each =>
                    each.OpCode.Code == Code.Newarr
                    && !IsHarmless(((TypeReference)each.Operand).FullName)
                )
            )
            .Select(CompiledCode.SiteOf);
        // One that is handed over is made elsewhere, but stays as long as its field.
        var kept = types
            .SelectMany(type => type.Fields)
            .Where(field =>
                field.FieldType is ArrayType array && !IsHarmless(array.ElementType.FullName)
            )
            .Select(field =>
                $"{CompiledCode.SiteOf(field.DeclaringType).Split('#')[0]}#{Name(field)}"
            );
        return [.. calls.Concat(made).Concat(kept).Distinct()];
    }

    /// <summary>A clone comes as an object.</summary>
    private static bool GivesArray(CompiledCall call) =>
        call.Target.EndsWith("::Clone", StringComparison.Ordinal)
        || Regex
            .Matches(call.Result, @"([^\s<>,]+)\[\]")
            .Any(array => !IsHarmless(array.Groups[1].Value));

    private static bool KeepsNumbers(string target) =>
        Regex.IsMatch(target, _collections) && !Regex.IsMatch(target, _harmlessCollection);

    private static bool IsHarmless(string element) => Regex.IsMatch(element, _harmless);

    /// <summary>
    /// The name in the source: the compiler calls the field of a property <c>&lt;Name&gt;</c> and a suffix. A
    /// variable of an <c>async</c> body has the name of the method, as the other finds in it do: a Debug build
    /// keeps every variable in a field, a Release build only those that live through an <c>await</c>.
    /// </summary>
    private static string Name(FieldDefinition field) =>
        Regex.Match(field.DeclaringType.Name, @"^<(\w+)>d") is { Success: true } method
            ? method.Groups[1].Value
        : Regex.Match(field.Name, @"^<(\w+)>") is { Success: true } property
            ? property.Groups[1].Value
        : field.Name;
}
