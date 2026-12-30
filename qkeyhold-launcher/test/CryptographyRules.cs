using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on where cryptography is written and which module
/// uses a library for it. They read the compiled code, <c>async</c> bodies included. Each is also run
/// on <see cref="CryptographyRuleSamples"/>, which breaks it.
/// </summary>
public sealed class CryptographyRules
{
    /// <summary>The namespace that every type of the library is in.</summary>
    private const string _library = @"^Org\.BouncyCastle(\.|$)";

    /// <summary>What an own cipher or hash calls: numbers that rotate, and vectors.</summary>
    private const string _ownCalls =
        @"^System\.(Numerics\.)?[\w`]+(<.*>)?::Rotate(Left|Right)$|^System\.Runtime\.Intrinsics\.|^System\.Numerics\.Vector";

    /// <summary>
    /// A type of .NET for algorithms as the base of a class: a hash, a cipher, random numbers or a
    /// transform. An exception and <c>CryptoStream</c> are none.
    /// </summary>
    private const string _ownBases = @"^System\.Security\.Cryptography\.\w+(?<!Exception|Stream)$";

    /// <summary>With bytes as the result: a loop in a native build for x86-64.</summary>
    private const string _shuffle = @"^System\.Runtime\.Intrinsics\.Vector128::Shuffle$";

    /// <summary>The bits of a number.</summary>
    private static readonly int[] _sizes = [8, 16, 32, 64];

    [Fact]
    public void Own_cryptography_is_in_its_module_only() =>
        Assert.Empty(Shipped.All.Except([Shipped.Crypto]).SelectMany(OwnCryptography));

    /// <summary>The rule would pass if it saw nothing.</summary>
    [Fact]
    public void The_rule_sees_the_module() =>
        Assert.Superset(
            new HashSet<string>(["Argon2Block", "Blake2b", "ChaCha20", "Salsa20"]),
            OwnCryptography(Shipped.Crypto)
                .Select(site => Regex.Match(site, @"\w+(?=#)").Value)
                .ToHashSet()
        );

    /// <summary>All results stay right without it, so no other test shows it.</summary>
    [Fact]
    public void Bytes_are_moved_by_one_method_that_asks_the_processor() =>
        Assert.Equal(["Crypto.Vectors#Shuffle"], ByteShuffles(Shipped.Crypto).Distinct());

    [Fact]
    public void The_rule_on_moved_bytes_finds_every_sample() =>
        Assert.Equal(
            Samples("OwnByteShuffle"),
            Found(ByteShuffles(typeof(CryptographyRuleSamples).Assembly))
        );

    [Fact]
    public void The_module_uses_core_only()
    {
        Assert.Equal(["QKeyhold.Core"], References(Shipped.Crypto));
        Assert.Contains(
            "BouncyCastle.Cryptography",
            References(typeof(CryptographyRuleSamples).Assembly)
        );
    }

    /// <summary>Another program can take the module with these types and nothing else of ours.</summary>
    [Fact]
    public void The_module_needs_few_types_of_core()
    {
        using var module = ModuleDefinition.ReadModule(Shipped.Crypto.Location);

        Assert.Equal(
            [
                "QKeyhold.Core.Cryptography.Argon2Cost",
                "QKeyhold.Core.Cryptography.Argon2Variant",
                "QKeyhold.Core.Cryptography.Argon2Version",
                "QKeyhold.Core.Cryptography.IArgon2",
                "QKeyhold.Core.Cryptography.IStreamCipher",
                "QKeyhold.Core.Cryptography.IStreamCiphers",
                "QKeyhold.Core.Security.SecretBytes",
            ],
            module
                .GetTypeReferences()
                .Select(type => type.FullName)
                .Where(name => name.StartsWith("QKeyhold.Core.", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)
        );
    }

    /// <summary>The library is for comparison in tests.</summary>
    [Fact]
    public void No_shipped_module_uses_the_library() =>
        Assert.Empty(Shipped.All.SelectMany(LibraryTypes));

    /// <summary>
    /// A package that no code uses is shipped too, and so is one that another package brings along. The
    /// build copies the lock files here.
    /// </summary>
    [Fact]
    public void No_lock_file_of_a_shipped_module_names_the_library()
    {
        var files = Directory
            .GetFiles(Path.Combine(AppContext.BaseDirectory, "locks"))
            .ToDictionary(
                path => Path.GetFileNameWithoutExtension(path),
                path =>
                    File.ReadAllText(path)
                        .Contains("BouncyCastle", StringComparison.OrdinalIgnoreCase)
            );

        // The tests of the launcher have the library.
        Assert.True(files.Remove("tests"));
        Assert.Equal(Shipped.All.Length, files.Count);
        Assert.DoesNotContain(true, files.Values);
    }

    [Fact]
    public void The_rule_on_own_cryptography_finds_every_sample() =>
        Assert.Equal(
            Samples("Own"),
            Found(OwnCryptography(typeof(CryptographyRuleSamples).Assembly))
        );

    [Fact]
    public void The_rule_on_the_library_finds_every_sample() =>
        Assert.Equal(
            Samples("Library"),
            Found(LibraryCalls(typeof(CryptographyRuleSamples).Assembly))
        );

    [Fact]
    public void The_rule_on_types_of_the_library_finds_the_sample() =>
        Assert.NotEmpty(LibraryTypes(typeof(CryptographyRuleSamples).Assembly));

    private static IEnumerable<string> References(Assembly assembly) =>
        assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Where(name => !name.StartsWith("System.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

    private static List<string> LibraryTypes(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. module
                .GetTypeReferences()
                .Select(type => type.FullName)
                .Where(name => Regex.IsMatch(name, _library)),
        ];
    }

    private static IEnumerable<string> LibraryCalls(Assembly assembly) =>
        CompiledCode
            .Calls(assembly)
            .Where(call => Regex.IsMatch(call.Target, _library))
            .Select(call => call.Site);

    private static IEnumerable<string> ByteShuffles(Assembly assembly) =>
        CompiledCode
            .Calls(assembly)
            .Where(call =>
                Regex.IsMatch(call.Target, _shuffle)
                && call.Result.Contains("Byte", StringComparison.Ordinal)
            )
            .Select(call => call.Site);

    private static IEnumerable<string> OwnCryptography(Assembly assembly) =>
        CompiledCode
            .Calls(assembly)
            .Where(call => Regex.IsMatch(call.Target, _ownCalls))
            .Select(call => call.Site)
            .Concat(ShiftedRotations(assembly))
            .Concat(DerivedAlgorithms(assembly))
            .Distinct();

    /// <summary>Names each class as <c>Outer#Name</c>.</summary>
    private static List<string> DerivedAlgorithms(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. module
                .GetTypes()
                .Where(type =>
                    type.Interfaces.Select(each => each.InterfaceType)
                        .Append(type.BaseType)
                        .Any(from => from is not null && Regex.IsMatch(from.FullName, _ownBases))
                )
                .Select(CompiledCode.SiteOf),
        ];
    }

    /// <summary>
    /// A rotation written with two shifts: by constants that add up to the size of the number. The
    /// right one is signed for a signed number and for one of 8 or 16 bits.
    /// </summary>
    private static List<string> ShiftedRotations(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        var sites = new List<string>();
        foreach (var method in module.GetTypes().SelectMany(type => type.Methods))
        {
            if (!method.HasBody)
            {
                continue;
            }
            var left = ShiftsBy(method, Code.Shl).ToHashSet();
            if (
                ShiftsBy(method, Code.Shr_Un)
                    .Concat(ShiftsBy(method, Code.Shr))
                    .Any(right => _sizes.Any(size => left.Contains(size - right)))
            )
            {
                sites.Add(CompiledCode.SiteOf(method));
            }
        }
        return sites;
    }

    private static IEnumerable<int> ShiftsBy(MethodDefinition method, Code shift) =>
        method
            .Body.Instructions.Where(each => each.OpCode.Code == shift)
            .Select(each => Constant(each.Previous))
            .OfType<int>();

    private static int? Constant(Instruction? instruction) =>
        instruction?.OpCode.Code switch
        {
            Code.Ldc_I4_S => (sbyte)instruction.Operand,
            Code.Ldc_I4 => (int)instruction.Operand,
            >= Code.Ldc_I4_0 and <= Code.Ldc_I4_8 => instruction.OpCode.Code - Code.Ldc_I4_0,
            _ => null,
        };

    private static IEnumerable<string> Found(IEnumerable<string> sites) =>
        sites
            .Where(site =>
                site.Contains($".{nameof(CryptographyRuleSamples)}#", StringComparison.Ordinal)
            )
            .Select(site => site[(site.IndexOf('#', StringComparison.Ordinal) + 1)..])
            .Distinct()
            .Order(StringComparer.Ordinal);

    private static IEnumerable<string> Samples(string prefix) =>
        typeof(CryptographyRuleSamples)
            .GetMembers(Shipped.Declared)
            .Select(member => member.Name)
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
}
