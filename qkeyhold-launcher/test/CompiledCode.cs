using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace QKeyhold.Launcher.Tests;

/// <summary>A call in the compiled code.</summary>
/// <param name="Type">The full name of the outermost type that makes it.</param>
/// <param name="Method">
/// The method of the source that makes it, also from a lambda, a local function or an
/// <c>async</c> body.
/// </param>
/// <param name="Target">What it calls, as <c>Namespace.Type::Method</c>.</param>
internal sealed record CompiledCall(string Type, string Method, string Target)
{
    /// <summary>The caller without the program's namespace, as <c>App.Log.UiActivity#Run</c>.</summary>
    internal string Site => $"{Type["QKeyhold.".Length..]}#{Method}";
}

/// <summary>Reads the calls of an assembly, where a rule on names in the source would miss some.</summary>
internal static partial class CompiledCode
{
    /// <summary>
    /// Returns every call, object creation and method reference. Left out is the <c>GetResult</c>
    /// each <c>await</c> becomes, which runs once the task is complete.
    /// </summary>
    internal static IReadOnlyList<CompiledCall> Calls(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. module
                .GetTypes()
                .SelectMany(type => type.Methods)
                .Where(method => method.HasBody)
                .SelectMany(method =>
                    Targets(method)
                        .Select(target => new CompiledCall(
                            Outermost(method.DeclaringType).FullName,
                            Named(method),
                            target
                        ))
                ),
        ];
    }

    /// <summary>
    /// Names what an instruction calls. <c>ToString</c> on a structure is a call of
    /// <c>System.Object</c> behind a prefix with the type.
    /// </summary>
    private static string Target(Instruction instruction)
    {
        var target = (MethodReference)instruction.Operand;
        var type =
            target.DeclaringType.FullName == "System.Object"
            && instruction.Previous is { OpCode.Code: Code.Constrained, Operand: TypeReference own }
                ? own
                : target.DeclaringType;
        return $"{type.FullName}::{target.Name}";
    }

    private static List<string> Targets(MethodDefinition method)
    {
        var targets = method
            .Body.Instructions.Where(instruction => instruction.Operand is MethodReference)
            .Select(Target)
            .ToList();
        if (IsAsyncBody(method))
        {
            // An await asks IsCompleted once before its GetResult; a call that blocks does not.
            var awaits = targets.Count(target => AwaiterMember(target) == "get_IsCompleted");
            for (; awaits > 0; awaits--)
            {
                targets.RemoveAt(targets.FindIndex(target => AwaiterMember(target) == "GetResult"));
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

    [GeneratedRegex(@"^System\.Runtime\.CompilerServices\.[^:]*Awaiter[^:]*::(\w+)$")]
    private static partial Regex Awaiter();

    /// <summary>The compiler names what it makes from a method <c>&lt;Method&gt;</c> and a suffix.</summary>
    [GeneratedRegex(@"<(\.?\w+)>")]
    private static partial Regex Source();
}
