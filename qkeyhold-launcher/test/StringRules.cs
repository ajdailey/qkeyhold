using System.Buffers.Text;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> on strings in the code that sees secrets. It is closed:
/// every call that returns a string counts, also one nobody thought of, and each method that makes
/// one is listed with what the string is.
/// </summary>
public sealed class StringRules
{
    private const string _collectors =
        @"\bSystem\.(Text\.StringBuilder|IO\.(Text|String|Stream)Writer|CodeDom\.Compiler\.IndentedTextWriter)\b";

    /// <summary>No value of a field or attachment and no key may pass through a listed method.</summary>
    private static readonly Dictionary<string, string> _reader = new()
    {
        ["Kdbx.Crypto.KeyFile#ReadElements"] = "Names, the version, and the checksum of the key",
        ["Kdbx.Crypto.KeyFile#TryReadXml"] = "The name of the root element",
        ["Kdbx.Editing.DatabaseFactory#Create"] = "The names of a new database and its root group",
        ["Kdbx.Editing.EditException#.ctor"] = "The name of the error",
        ["Kdbx.Editing.EntryDraft#SetAutoTypeWindows"] = "Titles of windows and their sequences",
        ["Kdbx.Format.KeyDerivationReader#DemandOnly"] = "Names of the parameters",
        ["Kdbx.Format.VariantReader#Name"] = "Names in the header, which is not encrypted",
        ["Kdbx.KdbxException#.ctor"] = "The name of the error",
        ["Kdbx.Memory.ModelMemory#Texts"] = "Texts that are strings already, only counted",
        ["Kdbx.Merging.ContentWriter#WriteColor"] = "A color",
        ["Kdbx.Merging.ContentWriter#WriteTags"] = "The tags of an item",
        ["Kdbx.Merging.DataMerger#Merge"] = "The names of custom data",
        ["Kdbx.Merging.GroupPlace#get_Path"] = "The names of groups",
        ["Kdbx.Merging.MergeRefusedException#.ctor"] = "The name of the reason",
        ["Kdbx.Merging.MergedGroup#get_Path"] = "The names of groups",
        ["Kdbx.Merging.MetaMerger#MergeSettings"] = "The color of the database",
        ["Kdbx.Merging.ProtectionMarks#Pairs"] = "The names of fields",
        ["Kdbx.Merging.UnknownMerger#Merge"] = "The names of unknown elements",
        ["Kdbx.WriteException#.ctor"] = "The name of the error",
        ["Kdbx.Xml.ElementNames#.cctor"] = "The names of the format",
        ["Kdbx.Xml.XmlCursor#CheckAttributes"] =
            "Names and values of unknown attributes, only counted",
        ["Kdbx.Xml.XmlCursor#get_LocalName"] = "The name of an element",
        ["Kdbx.Xml.XmlCursor#get_Name"] = "The namespace of an element",
        ["Kdbx.Xml.XmlCursor#IsMarked"] = "True or False",
        ["Kdbx.Xml.XmlCursor#MoveToRoot"] = "The declared encoding",
        ["Kdbx.Xml.XmlCursor#NumberAttribute"] = "The number of an attachment",
        ["Kdbx.Xml.XmlCursor#ReadForm"] = "Texts, numbers and times outside of the values",
        ["Kdbx.Xml.XmlCursor#ReadUnknown"] = "Names and attributes of an unknown element",
    };

    private static readonly Dictionary<string, string> _tool = new()
    {
        ["Tool.ConsolePassword#Read"] = "The number of a file descriptor",
        ["Tool.Program#Main"] = "The current folder",
        ["Tool.Tool#Describe"] = "What the header says, counts and reasons",
        ["Tool.Tool#Open"] = "The path of a file and the cost of the key",
        ["Tool.Tool#Refuse"] = "The name of the error",
        ["Tool.Tool#Rewrite"] = "The path of the new file and what it needs",
        ["Tool.Tool#Run"] = "The command, the path and the message of an error",
        ["Tool.Tool#WriteUsage"] = "The usage",
        ["Tool.ToolArguments#Parse"] = "The command line, which never holds a password",
    };

    [Fact]
    public void The_reader_makes_strings_in_the_listed_methods_only() =>
        Assert.Equal(Sorted(_reader), Sites(Shipped.Kdbx));

    [Fact]
    public void The_reader_collects_no_text() =>
        Assert.Empty(
            CompiledCode.Calls(Shipped.Kdbx).Where(CollectsText).Select(call => call.Site)
        );

    [Fact]
    public void The_rule_on_collected_text_finds_every_sample() =>
        Assert.Equal(
            ["Built", "BuiltInAsync", "Written", "WrittenInAsync"],
            CompiledCode
                .Calls(typeof(Samples).Assembly)
                .Where(call => call.Type == typeof(Samples).FullName && CollectsText(call))
                .Select(call => call.Method)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void The_tool_makes_strings_in_the_listed_methods_only() =>
        Assert.Equal(Sorted(_tool), Sites(Shipped.Tool));

    /// <summary>What holds secrets for every module makes no string at all.</summary>
    [Fact]
    public void The_types_for_secrets_make_no_string() =>
        Assert.DoesNotContain(Sites(Shipped.Core), site =>
            site.StartsWith("Core.Security.", StringComparison.Ordinal)
        );

    [Fact]
    public void The_cryptography_makes_no_string() => Assert.Empty(Sites(Shipped.Crypto));

    [Fact]
    public void The_rule_finds_every_sample() =>
        Assert.Equal(
            typeof(Samples)
                .GetMethods(Shipped.Declared)
                .Select(method => method.Name)
                .Where(name =>
                    !name.StartsWith("Allowed", StringComparison.Ordinal)
                    && !name.Contains('<', StringComparison.Ordinal)
                )
                .Append("PrintMembers")
                .Order(StringComparer.Ordinal),
            CompiledCode
                .Calls(typeof(Samples).Assembly)
                // The outermost type of the samples.
                .Where(call => call.Type == typeof(Samples).FullName && MakesString(call))
                .Select(call => call.Method)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    private static IEnumerable<string> Sorted(Dictionary<string, string> sites) =>
        sites.Keys.Order(StringComparer.Ordinal);

    private static IEnumerable<string> Sites(Assembly assembly) =>
        CompiledCode
            .Calls(assembly)
            .Where(MakesString)
            .Select(call => call.Site)
            .Distinct()
            .Order(StringComparer.Ordinal);

    /// <summary>
    /// Whether a method collects characters, which end in a string or in memory nobody clears. The
    /// compiler does so for a record.
    /// </summary>
    private static bool CollectsText(CompiledCall call) =>
        !call.IsGenerated && Regex.IsMatch($"{call.Target} {call.Result}", _collectors);

    /// <summary>
    /// A result of type object can be a string. A method of the same assembly is judged where it makes its string. The text the compiler writes
    /// for a record is made of the texts of its members, of which only one made of characters
    /// would show more than strings already do.
    /// </summary>
    private static bool MakesString(CompiledCall call) =>
        !call.IsOwn
        && Regex.IsMatch(call.Result, @"\bSystem\.(String|Object)\b(?!\.)")
        && (!call.IsGenerated || call.Target.Contains("System.Char", StringComparison.Ordinal));
}

/// <summary>One method for each way to make a string; those named <c>Allowed</c> make none.</summary>
internal static class Samples
{
    internal static string Characters(char[] value) => new(value);

    internal static string Text(ReadOnlySpan<char> value) => value.ToString();

    internal static string TextOfMemory(ReadOnlyMemory<char> value) => value.ToString();

    internal static string Decoded(byte[] value) => Encoding.UTF8.GetString(value);

    internal static async Task<string> DecodedInAsync(byte[] value)
    {
        await Task.Yield();
        return Encoding.UTF8.GetString(value);
    }

    internal static Func<byte[], string> DecodedByReference() => Encoding.UTF8.GetString;

    internal static Func<string> DecodedInLambda(byte[] value) =>
        () => Encoding.UTF8.GetString(value);

    internal static string Hexadecimal(byte[] value) => Convert.ToHexString(value);

    internal static string HexadecimalWithDashes(byte[] value) => BitConverter.ToString(value);

    internal static string Base64Text(byte[] value) => Base64Url.EncodeToString(value);

    internal static string Interpolated(ReadOnlySpan<char> value) => $"{value}";

    internal static async Task<string> InterpolatedInAsync(char value)
    {
        await Task.Yield();
        return $"{value} ";
    }

    internal static string Concatenated(ReadOnlySpan<char> value) => string.Concat(value, "a");

    internal static string ConcatenatedCharacters(char[] value) =>
        string.Concat(value.Where(char.IsLetter));

    internal static string Joined(char[] value) => string.Join("", value);

    internal static string Built(char[] value) => new StringBuilder().Append(value).ToString();

    internal static string Created(int length) =>
        string.Create(length, 'a', (span, c) => span.Fill(c));

    internal static string Written(char[] value)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        writer.Write(value);
        return writer.ToString();
    }

    internal static string Native(nint value) => Marshal.PtrToStringUni(value) ?? "";

    internal static string File(string value) => System.IO.File.ReadAllText(value);

    internal static async Task<string> FileInAsync(StreamReader value) =>
        await value.ReadToEndAsync();

    internal static string Element(XmlReader reader) => reader.ReadElementContentAsString();

    internal static string ElementAsObject(XmlReader reader) =>
        (string)reader.ReadElementContentAsObject();

    internal static object ElementKeptAsObject(XmlReader reader) =>
        reader.ReadElementContentAsObject();

    internal static async Task<object> ConvertedInAsync(char[] value)
    {
        await Task.Yield();
        return Convert.ChangeType(value, typeof(string), CultureInfo.InvariantCulture);
    }

    internal static object? CreatedByType(char[] value) =>
        Activator.CreateInstance(typeof(string), value);

    internal static object? Invoked(MethodInfo method, byte[] value) =>
        method.Invoke(Encoding.UTF8, [value]);

    internal static int ByReference(Dictionary<int, string> values) =>
        values.TryGetValue(1, out var value) ? value.Length : 0;

    internal static async Task<int> ByReferenceInAsync(Dictionary<int, string> values)
    {
        await Task.Yield();
        return values.Remove(1, out var value) ? value.Length : 0;
    }

    internal static async Task<string> BuiltInAsync(char[] value)
    {
        var builder = new StringBuilder();
        await Task.Yield();
        return builder.Append(value).ToString();
    }

    internal static async Task<string?> WrittenInAsync(StringWriter value)
    {
        await value.WriteAsync('a');
        return value.ToString();
    }

    internal static string? Attribute(XmlReader reader) => reader.GetAttribute("a");

    internal static string? Argument(Func<byte[], string> read, byte[] value) => read(value);

    internal static int ListOf(char[] value) => value.Select(_ => "a").ToList().Count;

    internal static int AllowedCharacters(XmlReader reader, char[] value) =>
        reader.ReadValueChunk(value, 0, value.Length);

    internal static async Task<int> AllowedInAsync(char[] value)
    {
        await Task.Yield();
        return value.Length;
    }

    internal static string AllowedText() => "a";

    /// <summary>The compiler writes the characters into the text of the record.</summary>
    internal sealed record InRecord(ReadOnlyMemory<char> Value);

    /// <summary>The compiler writes a string that is there already.</summary>
    internal sealed record AllowedInRecord(string Name, int Number);
}
