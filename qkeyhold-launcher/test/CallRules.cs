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
        @"^System\.(Threading\.(Tasks\.Task::Run|Tasks\.TaskFactory(`1)?::(StartNew|\.ctor)|Thread::Start|ThreadPool::|(Periodic)?Timer::\.ctor)|Timers\.)";

    private const string _blocking =
        @"^System\.(Threading\.Tasks\.(Value)?Task(`1)?(<.*>)?::(Wait|WaitAll|WaitAny|get_Result)|Threading\.(Thread::(Sleep|Join)|SemaphoreSlim::Wait|WaitHandle::(WaitOne|WaitAny|WaitAll|SignalAndWait)|ManualResetEventSlim::Wait|CountdownEvent::Wait|Barrier::SignalAndWait|Monitor::Wait)|Diagnostics\.Process::WaitForExit|Runtime\.CompilerServices\.[^:]*Awaiter[^:]*::GetResult)$";

    private const string _files =
        @"^System\.IO\.(File::(Move|Delete|Replace)|FileInfo::(MoveTo|Delete|Replace)|Directory(Info)?::(Move|MoveTo|Delete)|FileSystemInfo::Delete)$";

    private const string _streamNames = @"^System\.IO\.FileStream::get_Name$";

    private const string _clearing = @"^System\.Array::Clear$";

    private const string _hiddenText =
        @"^Avalonia\.Controls\.TextBox::(set_)?(PasswordChar|RevealPassword)(Property)?$";

    private const string _storedText =
        @"^QKeyhold\.Core\.Databases\.(IPrivateText::CopyTo|DatabaseList::ReadField)$";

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
            ["App.Browse.EntryTexts#CopyCell", "App.Browse.EntryTexts#Show"],
            Find(Shipped.All, _storedText)
                .Select(call => call.Site)
                .Distinct()
                .Order(StringComparer.Ordinal)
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
