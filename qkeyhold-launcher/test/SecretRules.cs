using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Org.BouncyCastle.Crypto.Parameters;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on secrets and on the cryptography library. Each is
/// also run on samples that break it.
/// </summary>
public sealed class SecretRules
{
    private const string _library = "BouncyCastle.Cryptography";

    /// <summary>What makes a string out of the content of a database or of a buffer.</summary>
    private const string _strings =
        @"^System\.(String::(\.ctor|Create)|Text\.\w*Encoding::GetString|Convert::To(Base64|Hex)String\w*|(ReadOnly)?Span`1<System\.Char>::ToString|IO\.StreamReader::\.ctor|Xml\.XmlReader::(Read\w*String|Read(Inner|Outer)Xml|ReadContentAs|ReadElementContentAs|get_Value|get_Item|GetAttribute)$)";

    /// <summary>
    /// The methods of the reader that make a string. A new one needs a review: no value of a field,
    /// no attachment and no key may pass through it.
    /// </summary>
    private static readonly string[] _stringSites =
    [
        "Kdbx.Crypto.KeyFile#ReadElements",
        "Kdbx.Format.VariantReader#Name",
        "Kdbx.Xml.XmlCursor#IsMarked",
        "Kdbx.Xml.XmlCursor#NumberAttribute",
        "Kdbx.Xml.XmlCursor#ReadString",
        "Kdbx.Xml.XmlCursor#ReadUnknown",
    ];

    [Fact]
    public void No_member_named_after_a_secret_is_a_string() =>
        Assert.Empty(Shipped.All.SelectMany(assembly => assembly.GetTypes()).SelectMany(Strings));

    [Fact]
    public void The_reader_makes_strings_in_the_listed_methods_only() =>
        Assert.Equal(_stringSites, StringSites(Shipped.Kdbx));

    [Fact]
    public void The_cryptography_library_is_in_no_public_signature() =>
        Assert.Empty(Shipped.Kdbx.GetExportedTypes().SelectMany(Exposed));

    [Fact]
    public void The_rule_on_names_finds_every_sample() =>
        Assert.Equal(
            ["Field", "InAsync", "InLambda", "List", "Parameter", "Property", "Result"],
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
    public void The_rule_on_calls_finds_every_sample() =>
        Assert.Equal(
            [
                "Attribute",
                "Characters",
                "Decoded",
                "DecodedInAsync",
                "Element",
                "Hexadecimal",
                "Text",
            ],
            CompiledCode
                .Calls(typeof(StringSamples).Assembly)
                // The outermost type of the samples.
                .Where(call => call.Type == typeof(SecretRules).FullName)
                .Where(call => Regex.IsMatch(call.Target, _strings))
                .Select(call => call.Method)
                .Distinct()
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

    private static IEnumerable<string> StringSites(Assembly assembly) =>
        CompiledCode
            .Calls(assembly)
            .Where(call => Regex.IsMatch(call.Target, _strings))
            .Select(call => call.Site)
            .Distinct()
            .Order(StringComparer.Ordinal);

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
                Regex.IsMatch(member.Name, "password|passphrase|secret", RegexOptions.IgnoreCase)
                && Parts(member.Type).Contains(typeof(string))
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

        internal static class Allowed
        {
            internal const string PasswordLabel = "";

            internal static void Use(ReadOnlySpan<char> password, string name) =>
                _ = password.Length + name.Length;
        }
    }

    /// <summary>One method for each way to make a string; <c>Allowed</c> makes none.</summary>
    private static class StringSamples
    {
        internal static string Characters(char[] value) => new(value);

        internal static string Text(ReadOnlySpan<char> value) => value.ToString();

        internal static string Decoded(byte[] value) => Encoding.UTF8.GetString(value);

        internal static async Task<string> DecodedInAsync(byte[] value)
        {
            await Task.Yield();
            return Encoding.UTF8.GetString(value);
        }

        internal static string Hexadecimal(byte[] value) => Convert.ToHexString(value);

        internal static string Element(XmlReader reader) => reader.ReadElementContentAsString();

        internal static string? Attribute(XmlReader reader) => reader.GetAttribute("a");

        internal static int Allowed(XmlReader reader, char[] value) =>
            reader.ReadValueChunk(value, 0, value.Length);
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
