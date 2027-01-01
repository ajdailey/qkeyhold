using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using QKeyhold.Core.Logging;
using QKeyhold.Core.Util.Os;
using static QKeyhold.Ui.Platform.ObjectiveC;

namespace QKeyhold.Ui.Platform;

/// <summary>
/// macOS: notifications of the workspace about sleep and about another user who takes the screen, and the one
/// of the system about the locked screen. Apple does not document the last one. They come on the main thread,
/// and the sleep waits until the call returns.
/// </summary>
/// <param name="log">Receives a failure of what a notification starts.</param>
internal sealed class MacDesktopWatch(ILogger log) : IDesktopWatch
{
    /// <summary>A class of our own in the Objective-C runtime. The process has it once.</summary>
    private const string _className = "QKeyholdDesktopWatch";

    /// <summary>Also while another program is in front, when the locks happen.</summary>
    private const nint _deliverAtOnce = 4;

    // The runtime calls them as long as the process lives.
    private static readonly Received _sleeps = (_, _, _) => Tell(DesktopChange.Sleeps);
    private static readonly Received _wakes = (_, _, _) => Tell(DesktopChange.Wakes);
    private static readonly Received _locks = (_, _, _) => Tell(DesktopChange.Locks);

    private static Action<DesktopChange, Action>? _told;
    private static ILogger? _log;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Received(nint self, nint selector, nint notification);

    /// <summary>The name of the notification for a change, as the tests send it.</summary>
    /// <param name="change">The change.</param>
    internal static string NameOf(DesktopChange change) =>
        change switch
        {
            DesktopChange.Sleeps => "NSWorkspaceWillSleepNotification",
            DesktopChange.Wakes => "NSWorkspaceDidWakeNotification",
            _ => "NSWorkspaceSessionDidResignActiveNotification",
        };

    /// <inheritdoc/>
    public IDisposable Start(
        Action<DesktopChange, Action> told,
        Action<DesktopChange, string?> missing
    )
    {
        LoadAppKit();
        var workspace = Workspace();
        var observer = Call(Call(Class(), "alloc"), "init");
        if (workspace == 0 || observer == 0)
        {
            missing(DesktopChange.Sleeps, "no workspace");
            missing(DesktopChange.Locks, "no workspace");
            return new End(() => { });
        }
        (_told, _log) = (told, log);
        foreach (var change in Enum.GetValues<DesktopChange>())
        {
            Send(
                workspace,
                Name("addObserver:selector:name:object:"),
                observer,
                Name(SelectorOf(change)),
                Text(NameOf(change)),
                0
            );
        }
        var system = Call(objc_getClass("NSDistributedNotificationCenter"), "defaultCenter");
        Send(
            system,
            Name("addObserver:selector:name:object:suspensionBehavior:"),
            observer,
            Name(SelectorOf(DesktopChange.Locks)),
            Text("com.apple.screenIsLocked"),
            0,
            _deliverAtOnce
        );
        return new End(() =>
        {
            (_told, _log) = (null, null);
            Send(workspace, Name("removeObserver:"), observer);
            Send(system, Name("removeObserver:"), observer);
            Call(observer, "release");
        });
    }

    /// <summary>Sends a notification to the observers in this process only.</summary>
    /// <param name="change">The change it tells of.</param>
    internal static void Post(DesktopChange change) =>
        Send(Workspace(), Name("postNotificationName:object:"), Text(NameOf(change)), 0);

    private static nint Workspace() =>
        Call(Call(objc_getClass("NSWorkspace"), "sharedWorkspace"), "notificationCenter");

    private static void Tell(DesktopChange change)
    {
        try
        {
            _told?.Invoke(change, () => { });
        }
        catch (Exception e)
        {
            // An exception must not pass through the code of the system, which would end the program.
            _log?.LogError(FailureText.Quiet(e), "Following the session failed");
        }
    }

    private static string SelectorOf(DesktopChange change) =>
        change switch
        {
            DesktopChange.Sleeps => "qkeyholdSleeps:",
            DesktopChange.Wakes => "qkeyholdWakes:",
            _ => "qkeyholdLocks:",
        };

    private static nint Class()
    {
        var found = objc_getClass(_className);
        if (found != 0)
        {
            return found;
        }
        var made = objc_allocateClassPair(objc_getClass("NSObject"), _className, 0);
        Add(DesktopChange.Sleeps, _sleeps);
        Add(DesktopChange.Wakes, _wakes);
        Add(DesktopChange.Locks, _locks);
        objc_registerClassPair(made);
        return made;

        // The types: no result, the object, the selector, one object.
        void Add(DesktopChange change, Received called) =>
            class_addMethod(
                made,
                Name(SelectorOf(change)),
                Marshal.GetFunctionPointerForDelegate(called),
                "v@:@"
            );
    }
}
