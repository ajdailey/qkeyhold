using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on what shipped code may call. Each is also run
/// on <see cref="CallRuleSamples"/>, which breaks it.
/// </summary>
public sealed class CallRules
{
    private const string _background =
        @"^System\.(Threading\.(Tasks\.Task::Run|Tasks\.Task(`1)?(<.*>)?::(\.ctor|Start|RunSynchronously)|Tasks\.TaskFactory(`1)?::(StartNew|\.ctor)|Tasks\.Parallel::|Thread::(Unsafe)?Start|ThreadPool::|(Periodic)?Timer::\.ctor)|Timers\.|Linq\.ParallelEnumerable::AsParallel)";

    private const string _blocking =
        @"^System\.(Threading\.Tasks\.(Value)?Task(`1)?(<.*>)?::(Wait|WaitAll|WaitAny|get_Result)|Threading\.(Thread::(Sleep|Join)|SemaphoreSlim::Wait|WaitHandle::(WaitOne|WaitAny|WaitAll|SignalAndWait)|ManualResetEventSlim::Wait|CountdownEvent::Wait|Barrier::SignalAndWait|Monitor::(Wait|Enter|TryEnter)|ReaderWriterLockSlim::(Try)?Enter\w+|ReaderWriterLock::(Acquire|UpgradeTo)\w+|SpinWait::\w+)|Diagnostics\.Process::WaitForExit|Runtime\.CompilerServices\.[^:]*Awaiter[^:]*::GetResult)$";

    private const string _files =
        @"^System\.IO\.(File::(Move|Delete|Replace)|FileInfo::(MoveTo|Delete|Replace)|Directory(Info)?::(Move|MoveTo|Delete)|FileSystemInfo::Delete)$";

    private const string _streamNames = @"^System\.IO\.FileStream::get_Name$";

    private const string _clearing = @"^System\.Array::Clear$";

    private const string _hiddenText =
        @"^Avalonia\.Controls\.TextBox::(set_)?(PasswordChar|RevealPassword)(Property)?$";

    private const string _storedText =
        @"^QKeyhold\.Core\.Databases\.(IPrivateText::CopyTo|DatabaseList::ReadField)$";

    private const string _clipboard =
        @"^Avalonia\.(Input\.Platform\.(IClipboard|ClipboardExtensions)::|Controls\.(TopLevel::(get_Clipboard|TryGetClipboard)|(TextBox|SelectableTextBlock)::(Copy|Cut)$)|Input\.DragDrop::DoDragDrop)";

    private const string _dialogs = @"^Avalonia\.Controls\.Window::ShowDialog$";

    private const string _bus = @"^Tmds\.DBus\.";

    /// <summary>The launcher, and a button that calls it by itself when it has an address.</summary>
    private const string _pages =
        @"^Avalonia\.(Platform\.Storage\.(ILauncher|LauncherExtensions)::|Controls\.HyperlinkButton::(set_)?NavigateUri)";

    /// <summary>The windows of the system to choose files and folders.</summary>
    private const string _choosers =
        @"^Avalonia\.(Platform\.Storage\.IStorageProvider::\w+Picker|Controls\.TopLevel::get_StorageProvider)";

    /// <summary>
    /// What opens an address or the name of another computer without a type of <c>System.Net</c>: the readers of
    /// XML take an address for a path, and a pipe has a server.
    /// </summary>
    private const string _remote =
        @"^System\.(Xml\.(XmlUrlResolver|XmlResolver|XmlSecureResolver)::|Xml\.XmlDocument::(Load|set_XmlResolver)$|Xml\.XPath\.XPathDocument::|Xml\.Linq\.(XDocument|XElement)::(Load|LoadAsync)$|Xml\.Xsl\.XslCompiledTransform::Load$|IO\.Pipes\.NamedPipeClientStream::)";

    /// <summary>The kinds of addresses of D-Bus that are no socket on this computer.</summary>
    private const string _remoteBus = "^(tcp|nonce-tcp|unixexec|autolaunch|launchd):";

    private static readonly Assembly[] _samples = [typeof(CallRuleSamples).Assembly];

    [Fact]
    public void Only_the_workers_start_background_work() =>
        Assert.Empty(
            Find(
                Shipped.All,
                _background,
                typeof(Core.Concurrency.Workers),
                // Its call waits for every helper at work, and its failure reaches the caller.
                Shipped.Crypto.GetType("QKeyhold.Crypto.LaneCrew")!
            )
        );

    [Fact]
    public void Nothing_blocks_on_a_task_but_the_exit() =>
        Assert.Empty(
            Find(
                Shipped.All,
                _blocking,
                typeof(Program).Assembly.GetType("QKeyhold.Launcher.Gui")!,
                typeof(Core.Util.Os.WindowsTraits)
            )
        );

    [Fact]
    public void Files_are_moved_and_deleted_through_the_os_seam() =>
        Assert.Empty(
            Find(
                Shipped.All,
                _files,
                typeof(Core.Util.Os.UnixTraits),
                typeof(Core.Util.Os.WindowsTraits)
            )
        );

    /// <summary>A stream made from a handle, as on Windows, has a text in place of its path.</summary>
    [Fact]
    public void Nothing_takes_a_path_from_a_stream() =>
        Assert.Empty(Find(Shipped.All, _streamNames));

    /// <summary>
    /// The compiler may leave out a clearing nobody reads after, but never one of
    /// <c>CryptographicOperations.ZeroMemory</c>. Closed for every array, because no rule sees which one
    /// holds a secret.
    /// </summary>
    [Fact]
    public void Arrays_are_cleared_by_the_method_for_secrets() =>
        Assert.Empty(Find(Shipped.All, _clearing));

    /// <summary>A text box keeps its text in strings. A secret goes into a <c>SecretField</c>.</summary>
    [Fact]
    public void No_text_box_hides_its_text() => Assert.Empty(Find(Shipped.All, _hiddenText));

    /// <summary>
    /// A title, user name, address or note is read where its copy is cleared and only what is on the screen
    /// becomes a string. A new name here needs a review of both.
    /// </summary>
    [Fact]
    public void Stored_texts_are_read_in_one_place() =>
        Assert.Equal(
            [
                // For a copy or a show by the user. The receiver disposes it.
                "App.Browse.EntryFields#Read",
                // For a search, which makes no string.
                "App.Browse.EntrySearch#Stored",
                "App.Browse.EntryTexts#CopyCell",
                "App.Browse.EntryTexts#Show",
            ],
            Find(Shipped.All, _storedText)
                .Select(call => call.Site)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    /// <summary>
    /// A value of a database goes onto the clipboard through <c>SecretClipboard</c>, which marks and clears it.
    /// <c>Desktop</c> copies what is no secret, and <c>SecretField</c> and <c>SecretMouse</c> paste. A new name here needs a review.
    /// </summary>
    [Fact]
    public void Only_the_listed_types_use_the_clipboard() =>
        Assert.Equal(
            [
                "Ui.Platform.Desktop",
                "Ui.Platform.SecretClipboard",
                "Ui.Secrets.SecretField",
                "Ui.Secrets.SecretMouse",
            ],
            Find(Shipped.All, _clipboard)
                .Select(call => call.Site.Split('#')[0])
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    /// <summary>
    /// The library for D-Bus opens its own sockets, which the rule on <c>System.Net</c> does not see. Its
    /// addresses pass <c>LocalBus</c>.
    /// </summary>
    [Fact]
    public void Only_the_listed_types_connect_to_a_bus() =>
        Assert.Equal(
            [
                "Ui.Platform.BusAddresses",
                "Ui.Platform.LinuxBus",
                "Ui.Platform.LinuxDesktopWatch",
                "Ui.Platform.LinuxSession",
            ],
            Find(Shipped.All, _bus)
                .Select(call => call.Site.Split('#')[0])
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void No_address_of_a_bus_on_another_computer_is_in_the_code() =>
        Assert.Empty(Shipped.All.SelectMany(each => Texts(each, _remoteBus)));

    [Fact]
    public void The_rule_on_addresses_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            ["TellsRemoteBus", "TellsRemoteBusInAsync"],
            Texts(typeof(CallRuleSamples).Assembly, _remoteBus)
                .Where(site => site.Contains("CallRuleSamples", StringComparison.Ordinal))
                .Select(site => site.Split('#')[1])
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void Nothing_reaches_another_computer_through_a_reader_or_a_pipe() =>
        Assert.Empty(Find(Shipped.All, _remote));

    /// <summary>A new name here needs a review of where its address comes from.</summary>
    [Fact]
    public void Only_the_desktop_opens_pages_and_folders() =>
        Assert.Equal(
            ["Ui.Platform.Desktop"],
            Find(Shipped.All, _pages).Select(call => call.Site.Split('#')[0]).Distinct()
        );

    /// <summary>It hides a shown password before the window of the system opens.</summary>
    [Fact]
    public void Only_the_file_chooser_opens_the_windows_for_files() =>
        Assert.Equal(
            ["Ui.Platform.FileChooser"],
            Find(Shipped.All, _choosers).Select(call => call.Site.Split('#')[0]).Distinct()
        );

    /// <summary>It takes the Minimize button from each window that blocks its owner.</summary>
    [Fact]
    public void Dialogs_open_in_one_place() =>
        Assert.Equal(
            ["Ui.Dialogs.Modal#Open"],
            Find(Shipped.All, _dialogs).Select(call => call.Site)
        );

    /// <summary>Without it .NET prints the message of the error, and Windows writes a report with memory.</summary>
    [Fact]
    public void Each_program_handles_what_nothing_catches() =>
        Assert.Equal(
            Shipped
                .All.Where(each => each.EntryPoint is not null)
                .Select(each => $"{each.EntryPoint!.DeclaringType!.FullName}#Main"),
            Find(Shipped.All, @"^QKeyhold\.Core\.Logging\.UnhandledErrors::Register$")
                .Select(call => $"{call.Type}#{call.Method}")
        );

    [Fact]
    public void Only_an_event_handler_is_async_void() => Assert.Empty(AsyncVoid(Shipped.All));

    [Theory]
    [InlineData(_background, "Starts")]
    [InlineData(_blocking, "Blocks")]
    [InlineData(_files, "Files")]
    [InlineData(_streamNames, "Names")]
    [InlineData(_clearing, "Clears")]
    [InlineData(_hiddenText, "Hides")]
    [InlineData(_storedText, "Reads")]
    [InlineData(_clipboard, "Shares")]
    [InlineData(_bus, "Connects")]
    [InlineData(_pages, "Opens")]
    [InlineData(_remote, "Reaches")]
    [InlineData(_choosers, "Picks")]
    [InlineData(_dialogs, "Dialog")]
    public void Each_call_rule_finds_every_sample_that_breaks_it(string rule, string prefix) =>
        Assert.Equal(
            Samples(prefix),
            Find(_samples, rule)
                .Where(call => call.Type == typeof(CallRuleSamples).FullName)
                .Select(call => call.Method)
                .Distinct()
                .Order(StringComparer.Ordinal)
        );

    [Fact]
    public void The_rule_on_async_void_finds_every_sample_that_breaks_it() =>
        Assert.Equal(
            ["VoidLambda", "VoidMethod"],
            AsyncVoid(_samples)
                .Select(method => Regex.Match(method, @"Void\w+").Value)
                .Order(StringComparer.Ordinal)
        );

    private static IEnumerable<CompiledCall> Find(
        IEnumerable<Assembly> assemblies,
        string forbidden,
        params Type[] allowed
    ) =>
        assemblies
            .SelectMany(CompiledCode.Calls)
            .Where(call => allowed.All(type => type.FullName != call.Type))
            .Where(call => Regex.IsMatch(call.Target, forbidden));

    /// <summary>The places with a text of the source that matches.</summary>
    private static IReadOnlyList<string> Texts(Assembly assembly, string forbidden) =>
        CompiledCode.Read(assembly, methods =>
            methods
                .Where(method =>
                    method.Body.Instructions.Any(each =>
                        each.Operand is string text && Regex.IsMatch(text, forbidden)
                    )
                )
                .Select(CompiledCode.SiteOf)
        );

    private static IEnumerable<string> AsyncVoid(IEnumerable<Assembly> assemblies) =>
        assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type.GetMethods(Shipped.Declared))
            .Where(method =>
                method.ReturnType == typeof(void)
                && method.IsDefined(typeof(AsyncStateMachineAttribute))
                && !IsEventHandler(method)
            )
            .Select(method => $"{method.DeclaringType}.{method.Name}");

    private static bool IsEventHandler(MethodInfo method) =>
        method.GetParameters() is [var sender, var data]
        && sender.ParameterType == typeof(object)
        && data.ParameterType.IsAssignableTo(typeof(EventArgs));

    private static IEnumerable<string> Samples(string prefix) =>
        typeof(CallRuleSamples)
            .GetMethods(Shipped.Declared)
            .Select(method => method.Name)
            .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
}
