using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Org.BouncyCastle.Crypto.Parameters;
using QKeyhold.Core.Security;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on secrets and on the cryptography library. Each is
/// also run on samples that break it, those on the text of a control and on the UI loop in
/// <see cref="SecretRuleSamples"/>.
/// </summary>
public sealed class SecretRules
{
    private const string _library = "BouncyCastle.Cryptography";

    private const string _loop = "StartWithClassicDesktopLifetime";

    /// <summary>
    /// Names of secrets. <c>pass</c> and <c>pwd</c> count as a word of a name only, because
    /// <c>Passes</c> is a number of rounds.
    /// </summary>
    private const string _names =
        "(?i:password|passphrase|passcode|secret|masterkey|privatekey)|(^|[a-z_<])(?i:pass|pwd)([A-Z_>]|$)";

    private const string _readOfSecret =
        @"^QKeyhold\.(Core\.Security\.Secret(Text|Characters)|Ui\.Secrets\.SecretBuffer)::get_(Span|Memory|Array)$";

    private const string _stringOfCharacters =
        @"^System\.(String::(\.ctor|Concat|Create)|(ReadOnly)?(Span|Memory)`1<System\.Char>::ToString|Text\.StringBuilder::|Runtime\.CompilerServices\.DefaultInterpolatedStringHandler::)";

    [Fact]
    public void No_member_named_after_a_secret_is_a_string() =>
        Assert.Empty(Shipped.All.SelectMany(assembly => assembly.GetTypes()).SelectMany(Strings));

    [Fact]
    public void The_cryptography_library_is_in_no_public_signature() =>
        Assert.Empty(
            Shipped.All.SelectMany(assembly => assembly.GetExportedTypes()).SelectMany(Exposed)
        );

    [Fact]
    public void The_rule_on_names_finds_every_sample() =>
        Assert.Equal(
            [
                "Field",
                "InAsync",
                "InLambda",
                "List",
                "MasterKey",
                "Parameter",
                "Property",
                "Result",
                "Short",
                "ShortWord",
            ],
            typeof(SecretSamples)
                .GetNestedTypes(Shipped.Declared)
                .Where(type =>
                    type.DeclaringType == typeof(SecretSamples)
                    && !type.Name.Contains('<', StringComparison.Ordinal)
                )
                .Where(type => Nested(type).SelectMany(Strings).Any())
                .Select(type => type.Name)
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void The_rule_on_signatures_finds_every_sample() =>
        Assert.Equal(
            ["InBase", "InField", "InParameter", "InProperty", "InResult", "InTask"],
            typeof(SignatureSamples)
                .GetNestedTypes()
                .Where(type => Exposed(type).Any())
                .Select(type => type.Name)
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void Every_ui_loop_runs_inside_the_secure_keyboard()
    {
        var loops = Loops(typeof(Program).Assembly);

        Assert.Equal(
            ["Launcher.Gui#Run", "Launcher.StartFailure#ShowWindow"],
            loops.Select(loop => loop.Method)
        );
        Assert.All(loops, loop => Assert.Null(loop.Defect));
    }

    [Fact]
    public void The_rule_on_the_ui_loop_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            [
                "AllowedLoop: ",
                "AllowedLoopBeforeRemoteBus: ",
                "AllowedLoopWithCatch: ",
                "AllowedLoopWithoutRemoteBus: ",
                "AllowedOtherEnd: ",
                "EndsAsDisposable: it ends before the loop",
                "EndsBeforeTheLoop: it ends before the loop",
                "EndsInALambdaScope: it ends before the loop",
                "EndsInsideBeforeTheLoop: it ends before the loop",
                "EndsOnlyWithoutFailure: no finally around the loop ends it",
                "EndsSomethingElse: no finally around the loop ends it",
                "StartsAfterTheLoop: no start before the loop",
                "StartsNever: no start before the loop",
            ],
            Loops(typeof(SecretRuleSamples).Assembly)
                .Select(loop => $"{loop.Method.Split('#')[1]}: {loop.Defect}")
                .Order(StringComparer.Ordinal)
        );

    /// <summary>The toolkit connects to what the environment names, also for the window of a failed start.</summary>
    [Fact]
    public void Every_ui_loop_runs_after_the_remote_buses_are_refused() =>
        Assert.Empty(LoopsWithRemoteBuses(typeof(Program).Assembly));

    [Fact]
    public void The_rule_on_remote_buses_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            Loops(typeof(SecretRuleSamples).Assembly)
                .Select(loop => loop.Method)
                .Where(site => !site.EndsWith("WithoutRemoteBus", StringComparison.Ordinal)),
            LoopsWithRemoteBuses(typeof(SecretRuleSamples).Assembly)
        );

    [Fact]
    public void No_control_s_string_becomes_a_secret() =>
        Assert.Empty(Shipped.All.SelectMany(SecretsFromControls).Distinct());

    [Fact]
    public void The_rule_on_strings_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            typeof(SecretRuleSamples)
                .GetMethods(Shipped.Declared)
                .Select(method => $"Launcher.Tests.{nameof(SecretRuleSamples)}#{method.Name}")
                .Where(name => name.Contains("#Copies", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            SecretsFromControls(typeof(SecretRuleSamples).Assembly)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    /// <summary>
    /// The toolkit takes a text for the clipboard as a string only. A new name here needs a review and a row in
    /// the table of copies that stay.
    /// </summary>
    [Fact]
    public void Only_the_clipboard_makes_a_string_of_a_secret() =>
        Assert.Equal(
            ["Ui.Platform.SecretTransfer#MakeText"],
            Shipped.All.SelectMany(StringsFromSecrets).Distinct()
        );

    [Fact]
    public void The_rule_on_strings_of_secrets_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            typeof(SecretRuleSamples)
                .GetMethods(Shipped.Declared)
                .Select(method => $"Launcher.Tests.{nameof(SecretRuleSamples)}#{method.Name}")
                .Where(name => name.Contains("#Makes", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            StringsFromSecrets(typeof(SecretRuleSamples).Assembly)
                .Where(name => name.Contains(nameof(SecretRuleSamples), StringComparison.Ordinal))
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    /// <summary>
    /// Finds fields, parameters and results. A local variable of an <c>async</c> body and one a
    /// lambda uses are fields in the compiled code, and a property is its methods.
    /// </summary>
    private static IEnumerable<string> Strings(Type type)
    {
        var members = type.GetFields(Shipped.Declared)
            .Where(field => !field.IsLiteral)
            .Select(field => (field.Name, Type: field.FieldType));
        foreach (var method in type.GetMethods(Shipped.Declared))
        {
            members = members.Append((method.Name, method.ReturnType)).Concat(Parameters(method));
        }
        foreach (var constructor in type.GetConstructors(Shipped.Declared))
        {
            members = members.Concat(Parameters(constructor));
        }
        return members
            .Where(member =>
                Regex.IsMatch(member.Name, _names) && Parts(member.Type).Contains(typeof(string))
            )
            .Select(member => $"{type.FullName}: {member.Name}");
    }

    private static IEnumerable<(string, Type)> Parameters(MethodBase method) =>
        method.GetParameters().Select(parameter => (parameter.Name ?? "", parameter.ParameterType));

    /// <summary>Finds types of the library in what other modules can see of a type.</summary>
    private static IEnumerable<string> Exposed(Type type)
    {
        var types = new List<Type?> { type.BaseType };
        types.AddRange(type.GetInterfaces());
        types.AddRange(
            type.GetFields(Shipped.Declared).Where(IsVisible).Select(field => field.FieldType)
        );
        types.AddRange(
            type.GetConstructors(Shipped.Declared)
                .Where(IsVisible)
                .SelectMany(Parameters)
                .Select(parameter => parameter.Item2)
        );
        foreach (var method in type.GetMethods(Shipped.Declared).Where(IsVisible))
        {
            types.Add(method.ReturnType);
            types.AddRange(Parameters(method).Select(parameter => parameter.Item2));
        }
        return types
            .OfType<Type>()
            .SelectMany(Parts)
            .Where(part => part.Assembly.GetName().Name == _library)
            .Select(part => $"{type.FullName} shows {part.FullName}");
    }

    private static bool IsVisible(FieldInfo field) =>
        field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly;

    private static bool IsVisible(MethodBase method) =>
        method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;

    /// <summary>A type with its element type and type arguments, however deep.</summary>
    private static IEnumerable<Type> Parts(Type type) =>
        type.GetGenericArguments()
            .Concat(type.GetElementType() is { } element ? [element] : [])
            .SelectMany(Parts)
            .Prepend(type);

    private static IEnumerable<Type> Nested(Type type) =>
        type.GetNestedTypes(Shipped.Declared).SelectMany(Nested).Prepend(type);

    /// <summary>
    /// Finds methods, with their lambdas and <c>async</c> bodies, that read text of a control and
    /// make a <see cref="SecretText"/>. A text handed on to another method first is not found.
    /// </summary>
    private static IEnumerable<string> SecretsFromControls(Assembly assembly) =>
        CompiledCode.Read(assembly, methods =>
            methods
                .GroupBy(CompiledCode.SiteOf)
                .Where(source =>
                {
                    var used = source.SelectMany(Members).ToList();
                    return used.Exists(IsSecretFromText) && used.Exists(IsTextOfControl);
                })
                .Select(source => source.Key)
        );

    /// <summary>
    /// Finds methods, with their lambdas and <c>async</c> bodies, that read the characters of a secret and make
    /// a string of characters. Characters handed on to another method first are not found.
    /// </summary>
    private static IEnumerable<string> StringsFromSecrets(Assembly assembly) =>
        CompiledCode
            .Calls(assembly)
            .GroupBy(call => call.Site)
            .Where(source =>
                source.Any(call => Regex.IsMatch(call.Target, _readOfSecret))
                && source.Any(call => Regex.IsMatch(call.Target, _stringOfCharacters))
            )
            .Select(source => source.Key);

    private static bool IsSecretFromText(MemberReference member) =>
        member.Name == ".ctor" && member.DeclaringType.FullName == typeof(SecretText).FullName;

    /// <summary>A type that is not nested has no declaring type.</summary>
    private static bool IsTextOfControl(MemberReference member) =>
        member.DeclaringType?.FullName.StartsWith("Avalonia.", StringComparison.Ordinal) == true
        && member switch
        {
            MethodReference method => method.Name.StartsWith("get_", StringComparison.Ordinal)
                && method.ReturnType.FullName == "System.String",
            FieldReference field => field.Name.EndsWith("TextProperty", StringComparison.Ordinal),
            _ => false,
        };

    private static IEnumerable<MemberReference> Members(MethodDefinition method) =>
        method.Body.Instructions.Select(each => each.Operand).OfType<MemberReference>();

    private static IReadOnlyList<(string Method, string? Defect)> Loops(Assembly assembly) =>
        CompiledCode.Read(assembly, methods =>
            methods
                .Select(method =>
                    (
                        Method: method,
                        Loop: method.Body.Instructions.FirstOrDefault(each =>
                            each.Operand is MethodReference { Name: _loop }
                        )
                    )
                )
                .Where(each => each.Loop is not null)
                .Select(each => (CompiledCode.SiteOf(each.Method), Defect(each.Method, each.Loop!)))
        );

    private static IReadOnlyList<string> LoopsWithRemoteBuses(Assembly assembly) =>
        CompiledCode.Read(assembly, methods =>
            methods
                .Where(method =>
                    method
                        .Body.Instructions.Select(each => (each.Operand as MethodReference)?.Name)
                        .FirstOrDefault(name => name is _loop or nameof(OsTraits.RefuseRemoteBuses))
                    == _loop
                )
                .Select(CompiledCode.SiteOf)
        );

    private static string? Defect(MethodDefinition method, Instruction loop)
    {
        var start = method.Body.Instructions.FirstOrDefault(each =>
            each.Operand is MethodReference { Name: nameof(SecureKeyboard.Start) } called
            && called.DeclaringType.FullName == typeof(SecureKeyboard).FullName
        );
        if (start is null || start.Offset > loop.Offset)
        {
            return "no start before the loop";
        }
        // The result goes into a local variable, or into a field where a lambda uses it.
        var kept = Place(start.Next);
        if (kept is not null && IsEndedBetween(start, loop, kept))
        {
            return "it ends before the loop";
        }
        var ends = method.Body.ExceptionHandlers.Any(handler =>
            handler.HandlerType == ExceptionHandlerType.Finally
            && handler.TryStart.Offset > start.Offset
            && handler.TryStart.Offset <= loop.Offset
            && handler.TryEnd.Offset > loop.Offset
            && Ends(handler, kept)
        );
        return ends ? null : "no finally around the loop ends it";
    }

    /// <summary>
    /// Looks for <c>Dispose</c> on the kept variable. An end in another method, or through another
    /// variable, is not found.
    /// </summary>
    private static bool IsEndedBetween(Instruction start, Instruction loop, object kept)
    {
        for (var each = start.Next; each is not null && each != loop; each = each.Next)
        {
            if (each.Operand is not MethodReference { Name: "Dispose" })
            {
                continue;
            }
            var before = each.Previous;
            // The test for null of "?." stands between the variable and the call.
            while (before.OpCode.Code is Code.Dup or Code.Pop or Code.Brtrue_S or Code.Br_S)
            {
                before = before.Previous;
            }
            if (Equals(Place(before), kept))
            {
                return true;
            }
        }
        return false;
    }

    private static bool Ends(ExceptionHandler handler, object? kept)
    {
        var body = new List<Instruction>();
        for (var each = handler.HandlerStart; each != handler.HandlerEnd; each = each.Next)
        {
            body.Add(each);
        }
        return kept is not null
            && body.Exists(each => Equals(Place(each), kept))
            && body.Exists(each => each.Operand is MethodReference { Name: "Dispose" });
    }

    /// <summary>The variable or field an instruction reads or writes, or null.</summary>
    private static object? Place(Instruction instruction) =>
        instruction.OpCode.Code switch
        {
            Code.Stloc_0 or Code.Ldloc_0 => 0,
            Code.Stloc_1 or Code.Ldloc_1 => 1,
            Code.Stloc_2 or Code.Ldloc_2 => 2,
            Code.Stloc_3 or Code.Ldloc_3 => 3,
            Code.Stloc_S or Code.Ldloc_S or Code.Stloc or Code.Ldloc => (
                (VariableDefinition)instruction.Operand
            ).Index,
            Code.Stfld or Code.Ldfld => ((FieldReference)instruction.Operand).FullName,
            _ => null,
        };

    /// <summary>One class for each way to hold a secret in a string; <c>Allowed</c> has none.</summary>
    private static class SecretSamples
    {
        internal static class Field
        {
            internal static readonly string? OldPassword = Environment.NewLine;
        }

        internal static class Property
        {
            internal static string? ClientSecret { get; set; }
        }

        internal static class Parameter
        {
            internal static void Use(string passphrase) => _ = passphrase;
        }

        internal static class Result
        {
            internal static string ReadPassword() => "";
        }

        internal static class List
        {
            internal static Dictionary<string, string[]> Passwords { get; } = [];
        }

        internal static class InAsync
        {
            internal static async Task<int> Use()
            {
                var password = Environment.NewLine;
                await Task.Yield();
                return password.Length;
            }
        }

        internal static class InLambda
        {
            internal static Func<int> Use()
            {
                var password = Environment.NewLine;
                return () => password.Length;
            }
        }

        internal static class MasterKey
        {
            internal static void Use(string databaseMasterKey) => _ = databaseMasterKey;
        }

        internal static class Short
        {
            internal static void Use(string pwd) => _ = pwd;
        }

        internal static class ShortWord
        {
            internal static string? UserPass { get; set; }
        }

        internal static class Allowed
        {
            internal const string PasswordLabel = "";

            internal static string? Passes { get; set; }

            internal static void Use(ReadOnlySpan<char> password, string name) =>
                _ = password.Length + name.Length;
        }
    }
}

/// <summary>One class for each place in a signature; the last two show nothing.</summary>
public static class SignatureSamples
{
    /// <summary>A base class.</summary>
    public class InBase() : KeyParameter([]);

    /// <summary>A field.</summary>
    public class InField
    {
#pragma warning disable CA1051 // The defect the rule must find.
        /// <summary>The sample.</summary>
        protected readonly KeyParameter? Key;
#pragma warning restore CA1051
    }

    /// <summary>A property.</summary>
    public class InProperty
    {
        /// <summary>The sample.</summary>
        public KeyParameter? Key { get; set; }
    }

    /// <summary>A parameter.</summary>
    public class InParameter
    {
        /// <summary>The sample.</summary>
        public static void Use(KeyParameter[] keys) => _ = keys;
    }

    /// <summary>A result.</summary>
    public class InResult
    {
        /// <summary>The sample.</summary>
        public static KeyParameter? Use() => null;
    }

    /// <summary>The result of an <c>async</c> method.</summary>
    public class InTask
    {
        /// <summary>The sample.</summary>
        public static async Task<List<KeyParameter>> Use()
        {
            await Task.Yield();
            return [];
        }
    }

    /// <summary>A private member.</summary>
    public class AllowedPrivate
    {
        private KeyParameter? _key;

        /// <summary>Uses the member.</summary>
        public void Use() => _key ??= new KeyParameter([]);
    }

    /// <summary>Only the body.</summary>
    public class AllowedBody
    {
        /// <summary>The sample.</summary>
        public static int Use() => new KeyParameter([]).KeyLength;
    }
}
