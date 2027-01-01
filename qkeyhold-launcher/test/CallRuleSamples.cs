using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Styling;
using QKeyhold.Core.Databases;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// Code that breaks the rules of <see cref="CallRules"/> and never runs. The first word of a name
/// is the rule it breaks; <c>Allowed</c> breaks none.
/// </summary>
internal static class CallRuleSamples
{
    internal static event EventHandler? Raised;

    internal static Task StartsTask() => Task.Run(() => { });

    internal static async Task StartsTaskInAsync() => await Task.Run(() => { });

#pragma warning disable CA2008 // The defect the rule must find.
    internal static async Task StartsFactoryTask() => await Task.Factory.StartNew(() => { });
#pragma warning restore CA2008

    internal static TaskFactory StartsByFactory() => new(CancellationToken.None);

    internal static async Task StartsThread()
    {
        await Task.Yield();
        new Thread(() => { }).Start();
    }

    internal static void StartsPoolWork() => ThreadPool.QueueUserWorkItem(_ => { });

    internal static object StartsTimer() => new Timer(_ => { });

    internal static async Task StartsPeriodicTimer()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));
        await timer.WaitForNextTickAsync();
    }

    internal static object StartsTimerOfTimers() => new System.Timers.Timer();

    internal static int BlocksOnResult(Task<int> task) => task.Result;

    internal static async Task<int> BlocksOnResultInAsync(Task<int> task)
    {
        await Task.Yield();
        return task.Result;
    }

    internal static int BlocksOnValueTask(ValueTask<int> task) => task.Result;

    internal static async Task BlocksOnWaitInAsync(Task task)
    {
        await task;
        task.Wait();
    }

    internal static async Task BlocksOnWaitAll(Task task)
    {
        await task;
        Task.WaitAll(task);
    }

    internal static void BlocksOnGetResult(Task task) => task.GetAwaiter().GetResult();

    internal static async Task BlocksOnGetResultInAsync(Task<int> task)
    {
        await task;
        task.GetAwaiter().GetResult();
    }

    internal static void BlocksOnConfigured(Task task) =>
        task.ConfigureAwait(false).GetAwaiter().GetResult();

    internal static void BlocksOnValueTaskGetResult(ValueTask task) =>
        task.GetAwaiter().GetResult();

    internal static async Task BlocksOnSleepInAsync()
    {
        await Task.Yield();
        Thread.Sleep(1);
    }

    internal static void BlocksOnThread(Thread thread) => thread.Join();

    internal static async Task BlocksOnSemaphoreInAsync(SemaphoreSlim semaphore)
    {
        await semaphore.WaitAsync();
        semaphore.Wait();
    }

    internal static void BlocksOnHandle(WaitHandle handle) => handle.WaitOne();

    internal static void BlocksOnAnyHandle(WaitHandle[] handles) => WaitHandle.WaitAny(handles);

    internal static void BlocksOnAllHandles(WaitHandle[] handles) => WaitHandle.WaitAll(handles);

    internal static void BlocksOnTwoHandles(WaitHandle first, WaitHandle second) =>
        WaitHandle.SignalAndWait(first, second);

    internal static void BlocksOnEvent(ManualResetEventSlim signal) => signal.Wait();

    internal static void BlocksOnCountdown(CountdownEvent countdown) => countdown.Wait();

    internal static void BlocksOnBarrier(Barrier barrier) => barrier.SignalAndWait();

    internal static void BlocksOnMonitor(object gate) => Monitor.Wait(gate);

    internal static Func<Task> BlocksInLambda(Process process) =>
        async () =>
        {
            await process.WaitForExitAsync();
            process.WaitForExit();
        };

    internal static IEnumerable<int> BlocksInIterator(Task<int> task)
    {
        yield return task.Result;
    }

    internal static async Task FilesInAsync(string path)
    {
        await Task.Yield();
        File.Delete(path);
    }

    internal static string NamesStream(FileStream stream) => stream.Name;

    internal static async Task<string> NamesStreamInAsync(FileStream stream)
    {
        await stream.FlushAsync();
        return stream.Name;
    }

    internal static void ClearsCharacters(char[] text) => Array.Clear(text);

    internal static async Task ClearsPartInAsync(char[] text)
    {
        await Task.Yield();
        Array.Clear(text, 0, 1);
    }

    internal static object HidesByCharacter() => new TextBox { PasswordChar = '*' };

    internal static async Task HidesInAsync(TextBox box)
    {
        await Task.Yield();
        box.RevealPassword = false;
    }

    internal static void HidesByProperty(TextBox box) =>
        box.SetValue(TextBox.PasswordCharProperty, '*');

    internal static object HidesByStyle() => new Setter(TextBox.PasswordCharProperty, '*');

    internal static async Task<int> AllowedAwaits(Task task, Task<int> value, Process process)
    {
        await task;
        await task.ConfigureAwait(false);
        await task.WaitAsync(TimeSpan.FromDays(1));
        await process.WaitForExitAsync();
        await using var nothing = new MemoryStream();
        return await value + await new ValueTask<int>(value).ConfigureAwait(false);
    }

    internal static async void VoidMethod() => await Task.Yield();

    internal static Action VoidLambda() => async () => await Task.Yield();

    internal static void AllowedHandlers()
    {
        Raised += async (_, _) => await Task.Yield();
        Raised += AllowedHandler;
        Raised?.Invoke(null, EventArgs.Empty);
    }

    private static async void AllowedHandler(object? sender, EventArgs e) => await Task.Yield();

    internal static int ReadsText(IPrivateText text) => text.CopyTo(new char[1]);

    internal static async Task<int> ReadsTextInAsync(EntryItem entry)
    {
        await Task.Yield();
        return entry.Title!.CopyTo(new char[1]);
    }

    internal static Func<char[], int> ReadsTextInLambda(EntryDetails details) =>
        target => details.Notes!.CopyTo(target);

    internal static async Task ReadsFieldInAsync(DatabaseList list, FieldItem field)
    {
        await Task.Yield();
        using var value = list.ReadField(field);
    }
}
