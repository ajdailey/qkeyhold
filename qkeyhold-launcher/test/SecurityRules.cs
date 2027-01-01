using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on who may open files, start processes, load code
/// and use native memory. They read the compiled code. Each is also run on
/// <see cref="SecurityRuleSamples"/>, which breaks it.
/// </summary>
public sealed class SecurityRules
{
    private const string _files =
        @"^System\.IO\.(File|Directory|FileInfo|DirectoryInfo|FileStream|RandomAccess|FileSystemWatcher|MemoryMappedFiles\.MemoryMappedFile|Compression\.ZipFile\w*)::|^System\.IO\.Stream(Reader|Writer)::\.ctor\(System\.String|"
        + _byName;

    /// <summary>Calls of other libraries that open or write a file when they get its name.</summary>
    private const string _byName =
        @"^System\.Xml\.(XmlReader|XmlWriter|Linq\.X(Document|Element))::(Create|Load|Save)\(System\.String|^System\.Xml\.(XmlDocument::(Load|Save)|Xml(Text)?(Reader|Writer)::\.ctor)\(System\.String|^Avalonia\.(Media\.Imaging\.\w*Bitmap|Controls\.WindowIcon)::(\.ctor|Save)\(System\.String|^Avalonia\.Platform\.Storage\.IStorage(File|Folder)::(Open|Create)|^System\.Xml\.Xsl\.XslCompiledTransform::Load\(System\.String|^System\.Data\.Data(Set|Table)::(Read|Write|Infer)Xml(Schema)?\(System\.String|^System\.Security\.Cryptography\.X509Certificates\.X509(Certificate(2|2Collection|Loader)?::(\w+File|Import\(System\.String|\.ctor\(System\.String))";

    /// <summary>Calls that create something every account may read, whatever the caller wants.</summary>
    private const string _openCreations =
        @"^System\.IO\.(File::(WriteAll|AppendAll|AppendText|Create|Copy|OpenWrite|OpenHandle|Open\()|Directory(Info)?::Create|FileInfo::(Append|Copy|Create|Open)|Compression\.ZipFile\w*::(Extract|Create))|^System\.IO\.(StreamWriter::\.ctor\(System\.String|FileStream::\.ctor\(System\.String)|^System\.Xml\.(XmlWriter::Create|Linq\.X(Document|Element)::Save|XmlDocument::Save|XmlTextWriter::\.ctor)\(System\.String|^System\.Data\.Data(Set|Table)::WriteXml(Schema)?\(System\.String|^Avalonia\.(Media\.Imaging\.\w*Bitmap::Save\(System\.String|Platform\.Storage\.IStorage(File::OpenWrite|Folder::Create))";

    /// <summary>Calls that create a file others may read because its folder says so.</summary>
    private const string _folderAccess =
        @"^QKeyhold\.Core\.(Util\.Os\.\w+Traits::CreateWithFolderAccess|IO\.AtomicFile::WriteWithFolderAccess)\(";

    private const string _processes = @"^System\.Diagnostics\.Process(::Start|StartInfo::\.ctor)";

    private const string _shells =
        @"^System\.Diagnostics\.(ProcessStartInfo::(set_Arguments|set_UseShellExecute|\.ctor\(System\.String,System\.String\))|Process::Start\(System\.String,System\.String[,)])";

    private const string _certificates =
        @"^System\.Net\..*(CertificateValidationCallback|CertificateCustomValidationCallback|DangerousAcceptAny|ServicePointManager)|X509ChainPolicy::set_(VerificationFlags|TrustMode)";

    private const string _native =
        @"^System\.Runtime\.(InteropServices\.((Marshal|NativeLibrary|NativeMemory|GCHandle)::|MemoryMarshal::(Get\w*Reference|Create\w*Span))|CompilerServices\.Unsafe::|Intrinsics\.\w+::(Load|Store))";

    private const string _dynamicCode =
        @"^System\.(Activator::CreateInstance\((System\.Type|System\.String)|Type::(GetType\(System\.String|InvokeMember)|Reflection\.(Assembly::(Load|UnsafeLoad)|Emit\.|MethodBase::Invoke|ConstructorInfo::Invoke)|Runtime\.Loader\.|Linq\.Expressions\..*::Compile)";

    /// <summary>A new name here needs a review of where its paths come from.</summary>
    private static readonly string[] _fileTypes =
    [
        "QKeyhold.Core.IO.AtomicFile",
        "QKeyhold.Core.IO.ConfiguredPath",
        "QKeyhold.Core.IO.SafePath",
        "QKeyhold.Core.IO.SteadyFile",
        "QKeyhold.Core.Storage.DatabaseBackups",
        // It asks for date and size of the opened database and opens no file.
        "QKeyhold.Core.Storage.FileLook",
        "QKeyhold.Core.Storage.LocalSave",
        // It watches the folder of the opened database and opens no file.
        "QKeyhold.Core.Storage.LocalWatch",
        // It lists its own folder in the settings folder, whose names are random.
        "QKeyhold.Core.Storage.RecoveryFolder",
        // Its paths come from RecoveryFolder.
        "QKeyhold.Core.Storage.RecoverySlot",
        "QKeyhold.Core.Storage.TemporaryFile",
        "QKeyhold.Core.Config.SettingsLocation",
        "QKeyhold.Core.Logging.CrashLog",
        "QKeyhold.Core.Logging.LogFile",
        "QKeyhold.Core.Util.Os.LinuxFile",
        // It wraps a file that UnixFile has opened and gets no path.
        "QKeyhold.Core.Util.Os.LockedFile",
        "QKeyhold.Core.Util.Os.MacTraits",
        "QKeyhold.Core.Util.Os.UnixFile",
        "QKeyhold.Core.Util.Os.UnixTraits",
        "QKeyhold.Core.Util.Os.WindowsAccess",
        "QKeyhold.Core.Util.Os.WindowsTraits",
        "QKeyhold.Tool.ConsolePassword",
        "QKeyhold.Tool.Tool",
        "QKeyhold.Ui.Platform.Desktop",
    ];

    [Fact]
    public void Files_are_opened_only_by_the_listed_types()
    {
        var callers = Find(Shipped.All, _files).Select(call => call.Type).Distinct().Order();

        // Equal, so the list holds only types that open files.
        Assert.Equal(_fileTypes.Order(), callers);
    }

    [Fact]
    public void Nothing_is_created_with_default_permissions() =>
        Assert.DoesNotContain(Find(Shipped.All, _openCreations), call =>
            call.Type
                is not (
                    "QKeyhold.Core.Util.Os.UnixTraits"
                    or "QKeyhold.Core.Util.Os.WindowsAccess"
                    or "QKeyhold.Core.Util.Os.WindowsTraits"
                    // It opens /dev/fd for reading, which OsTraits refuses because it is no file.
                    or "QKeyhold.Tool.ConsolePassword"
                )
        );

    /// <summary>A new name here needs a review of whether its file is the user's or the program's.</summary>
    [Fact]
    public void No_file_gets_the_access_of_its_folder() =>
        Assert.Equal(
            ["QKeyhold.Core.IO.AtomicFile"],
            Find(Shipped.All, _folderAccess).Select(call => call.Type).Distinct().Order()
        );

    [Fact]
    public void Processes_start_only_in_platform_namespaces() =>
        Assert.DoesNotContain(Find(Shipped.All, _processes), call => !IsPlatform(call));

    [Fact]
    public void No_process_starts_through_a_shell_or_a_command_string() =>
        Assert.Empty(Find(Shipped.All, _shells));

    [Fact]
    public void The_system_checks_every_certificate() =>
        Assert.Empty(Find(Shipped.All, _certificates));

    [Fact]
    public void Native_memory_and_libraries_stay_in_platform_namespaces() =>
        Assert.DoesNotContain(Find(Shipped.All, _native), call => !IsPlatform(call));

    [Fact]
    public void No_code_is_loaded_or_called_by_name() =>
        Assert.Empty(Find(Shipped.All, _dynamicCode));

    [Theory]
    [InlineData(_files, "Files", "Creates")]
    [InlineData(_openCreations, "Creates")]
    [InlineData(_folderAccess, "FolderAccess")]
    [InlineData(_processes, "Starts", "Shell")]
    [InlineData(_shells, "Shell")]
    [InlineData(_certificates, "Certificate")]
    [InlineData(_native, "Native")]
    [InlineData(_dynamicCode, "Dynamic")]
    public void Each_rule_finds_every_sample_that_breaks_it(
        string rule,
        string prefix,
        string? also = null
    )
    {
        var samples = typeof(SecurityRuleSamples)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Select(method => method.Name)
            .ToList();
        var found = Find([typeof(SecurityRuleSamples).Assembly], rule)
            .Where(call => call.Type == typeof(SecurityRuleSamples).FullName)
            .Select(call => call.Method)
            .Distinct()
            .ToLookup(name => name.StartsWith(prefix, StringComparison.Ordinal));

        Assert.Equal(
            samples.Where(name => name.StartsWith(prefix, StringComparison.Ordinal)).Order(),
            found[true].Order()
        );
        Assert.All(found[false], name => Assert.StartsWith(also ?? prefix, name));
    }

    private static bool IsPlatform(Call call) =>
        call.Type.StartsWith("QKeyhold.Core.Util.Os.", StringComparison.Ordinal)
        || call.Type[..call.Type.LastIndexOf('.')].EndsWith(".Platform", StringComparison.Ordinal);

    private static List<Call> Find(IEnumerable<Assembly> assemblies, string forbidden)
    {
        var calls = new List<Call>();
        foreach (var assembly in assemblies)
        {
            using var module = ModuleDefinition.ReadModule(assembly.Location);
            calls.AddRange(
                module
                    .GetTypes()
                    // The compiler's own helpers, for example for a list of constants.
                    .Where(type => !Outermost(type).Name.StartsWith('<'))
                    .SelectMany(type => type.Methods)
                    .Where(method => method.HasBody)
                    .SelectMany(method =>
                        method
                            .Body.Instructions.Select(instruction => instruction.Operand)
                            .OfType<MethodReference>()
                            .Select(target => new Call(
                                Outermost(method.DeclaringType).FullName,
                                NameOf(method),
                                Describe(target)
                            ))
                    )
                    .Where(call => Regex.IsMatch(call.Target, forbidden))
            );
        }
        return calls;
    }

    /// <summary>The method in the source: the compiler puts an async body into a type of its own.</summary>
    private static string NameOf(MethodDefinition method)
    {
        var type = method.DeclaringType.Name;
        return method.Name == "MoveNext" && type.StartsWith('<')
            ? type[1..type.IndexOf('>', StringComparison.Ordinal)]
            : method.Name;
    }

    private static string Describe(MethodReference target)
    {
        var parameters = target.Parameters.Select(parameter => parameter.ParameterType.FullName);
        return $"{target.DeclaringType.FullName}::{target.Name}({string.Join(',', parameters)})";
    }

    private static TypeDefinition Outermost(TypeDefinition type) =>
        type.DeclaringType is null ? type : Outermost(type.DeclaringType);

    /// <summary>A call: who makes it, and <c>Namespace.Type::Method(ParameterTypes)</c>.</summary>
    private sealed record Call(string Type, string Method, string Target);
}
