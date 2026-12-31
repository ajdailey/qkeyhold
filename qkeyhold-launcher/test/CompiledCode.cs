using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace QKeyhold.Launcher.Tests;

/// <summary>A call or a use of a field in the compiled code.</summary>
/// <param name="Type">The full name of the outermost type that makes it.</param>
/// <param name="Method">
/// The method of the source that makes it, also from a lambda, a local function or an
/// <c>async</c> body.
/// </param>
/// <param name="Target">What it uses, as <c>Namespace.Type::Member</c>.</param>
/// <param name="Result">
/// The full names of what the call returns and of its parameters by reference, with the type arguments
/// in place. Of the constructors, only those of a string return something. Empty for a field.
/// </param>
/// <param name="IsOwn">Whether the target is in the same assembly.</param>
/// <param name="IsGenerated">Whether the compiler wrote the calling method, as for a record.</param>
internal sealed record CompiledCall(
    string Type,
    string Method,
    string Target,
    string Result,
    bool IsOwn,
    bool IsGenerated
)
{
    /// <summary>The caller without the program's namespace, as <c>App.Log.UiActivity#Run</c>.</summary>
    internal string Site => $"{Type["QKeyhold.".Length..]}#{Method}";
}

/// <summary>Reads the calls of an assembly, where a rule on names in the source would miss some.</summary>
internal static partial class CompiledCode
{
    /// <summary>
    /// Returns every call, object creation, method reference and use of a field, and each cast to a
    /// string as <c>System.String::cast</c>. Left out is the <c>GetResult</c> each <c>await</c>
    /// becomes, which runs once the task is complete.
    /// </summary>
    internal static IReadOnlyList<CompiledCall> Calls(Assembly assembly)
    {
        return Read(assembly, methods =>
            methods.SelectMany(method =>
                Targets(method)
                    .Select(target => new CompiledCall(
                        Outermost(method.DeclaringType).FullName,
                        Named(method),
                        target.Name,
                        target.Result,
                        target.IsOwn,
                        method.CustomAttributes.Any(attribute =>
                            attribute.AttributeType.Name == "CompilerGeneratedAttribute"
                        )
                    ))
            )
        );
    }

    /// <summary>Looks at every method with a body.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <param name="find">Returns what it finds.</param>
    internal static IReadOnlyList<T> Read<T>(
        Assembly assembly,
        Func<IEnumerable<MethodDefinition>, IEnumerable<T>> find
    )
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. find(
                module.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody)
            ),
        ];
    }

    /// <summary>The method of the source, as <see cref="CompiledCall.Site"/> writes it.</summary>
    internal static string SiteOf(MethodDefinition method) =>
        $"{Outermost(method.DeclaringType).FullName["QKeyhold.".Length..]}#{Named(method)}";

    /// <summary>A type in another one, or itself, in the same form.</summary>
    internal static string SiteOf(TypeDefinition type) =>
        $"{Outermost(type).FullName["QKeyhold.".Length..]}#{type.Name}";

    /// <summary>
    /// Names what an instruction uses. <c>ToString</c> on a structure is a call of
    /// <c>System.Object</c> behind a prefix with the type.
    /// </summary>
    private static (string Name, string Result, bool IsOwn) Target(Instruction instruction)
    {
        if (instruction.Operand is FieldReference field)
        {
            return (
                $"{field.DeclaringType.FullName}::{field.Name}",
                "",
                field.DeclaringType.GetElementType().Scope is ModuleDefinition
            );
        }
        if (instruction.Operand is not MethodReference target)
        {
            return ("System.String::cast", "System.String", false);
        }
        var type =
            target.DeclaringType.FullName == "System.Object"
            && instruction.Previous is { OpCode.Code: Code.Constrained, Operand: TypeReference own }
                ? own
                : target.DeclaringType;
        return (
            $"{type.FullName}::{target.Name}",
            Result(target),
            target.DeclaringType.GetElementType().Scope is ModuleDefinition
        );
    }

    /// <summary>
    /// Names the type a call returns. A generic one names its parameters <c>!0</c> for the type and
    /// <c>!!0</c> for the method.
    /// </summary>
    private static string Result(MethodReference target)
    {
        if (target.Name == ".ctor")
        {
            return target.DeclaringType.FullName == "System.String" ? "System.String" : "";
        }
        var method = target.GetElementMethod();
        var results = method
            .Parameters.Select(parameter => parameter.ParameterType)
            // An "in" parameter is by reference too and gives nothing back.
            .Where(type => type is ByReferenceType)
            .Prepend(method.ReturnType)
            .Select(type => type.FullName);
        var ofMethod = (target as GenericInstanceMethod)?.GenericArguments;
        var ofType = (target.DeclaringType as GenericInstanceType)?.GenericArguments;
        return Parameter()
            .Replace(string.Join(" ", results), match =>
            {
                var arguments = match.Groups[1].Length == 2 ? ofMethod : ofType;
                var index = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                return arguments is null ? match.Value : arguments[index].FullName;
            });
    }

    private static bool IsCastToString(Instruction instruction) =>
        instruction
            is {
                OpCode.Code: Code.Castclass or Code.Isinst,
                Operand: TypeReference { FullName: "System.String" }
            };

    private static List<(string Name, string Result, bool IsOwn)> Targets(MethodDefinition method)
    {
        var targets = method
            .Body.Instructions.Where(instruction =>
                instruction.Operand is MethodReference or FieldReference
                || IsCastToString(instruction)
            )
            .Select(Target)
            .ToList();
        if (IsAsyncBody(method))
        {
            // An await asks IsCompleted once before its GetResult; a call that blocks does not.
            var awaits = targets.Count(target => AwaiterMember(target.Name) == "get_IsCompleted");
            for (; awaits > 0; awaits--)
            {
                targets.RemoveAt(
                    targets.FindIndex(target => AwaiterMember(target.Name) == "GetResult")
                );
            }
        }
        return targets;
    }

    private static bool IsAsyncBody(MethodDefinition method) =>
        method.Name == "MoveNext"
        && method.DeclaringType.Interfaces.Any(each =>
            each.InterfaceType.FullName == "System.Runtime.CompilerServices.IAsyncStateMachine"
        );

    private static string? AwaiterMember(string target) =>
        Awaiter().Match(target) is { Success: true } found ? found.Groups[1].Value : null;

    private static string Named(MethodDefinition method)
    {
        var name = Source().Match(method.Name);
        for (var type = method.DeclaringType; !name.Success && type is not null; )
        {
            name = Source().Match(type.Name);
            type = type.DeclaringType;
        }
        return name.Success ? name.Groups[1].Value : method.Name;
    }

    private static TypeDefinition Outermost(TypeDefinition type) =>
        type.DeclaringType is null ? type : Outermost(type.DeclaringType);

    [GeneratedRegex(@"(!!?)(\d+)")]
    private static partial Regex Parameter();

    [GeneratedRegex(@"^System\.Runtime\.CompilerServices\.[^:]*Awaiter[^:]*::(\w+)$")]
    private static partial Regex Awaiter();

    /// <summary>The compiler names what it makes from a method <c>&lt;Method&gt;</c> and a suffix.</summary>
    [GeneratedRegex(@"<(\.?\w+)>")]
    private static partial Regex Source();
}
