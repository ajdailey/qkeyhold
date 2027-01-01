using System.Globalization;
using QKeyhold.Core.Util.Os;

namespace QKeyhold.Core.Tests.Util;

/// <summary>What the program asks of the system before the first password, and the clock for the sleep.</summary>
public sealed class ProtectionTests
{
    /// <summary>Runs only when named, as the limit stays for the process and what it starts.</summary>
    [Fact(Explicit = true)]
    public async Task Keeps_out()
    {
        Assert.Null(OsTraits.Current.KeepOutOfDumps());
        if (OperatingSystem.IsLinux())
        {
            var line = (await File.ReadAllLinesAsync("/proc/self/limits", Cancel)).Single(each =>
                each.StartsWith("Max core file size", StringComparison.Ordinal)
            );
            // At 0 the kernel still hands the memory to a crash service, at 1 it does not.
            Assert.Equal("1", line["Max core file size".Length..].TrimStart().Split(' ')[0]);
        }
        else if (OperatingSystem.IsMacOS())
        {
            Assert.Equal("0", (await ChildTest.OutputAsync("/bin/sh", ["-c", "ulimit -c"])).Trim());
        }
        // A second call is no failure.
        Assert.Null(OsTraits.Current.KeepOutOfDumps());
    }

    [Fact]
    public async Task The_memory_is_kept_out_of_core_files()
    {
        var (code, text) = await ChildTest.RunAsync(typeof(ProtectionTests), nameof(Keeps_out));

        Assert.True(code == 0, text);
        Assert.Contains("Failed: 0", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unix:path=/run/mock", null)]
    [InlineData("unix:path=/run/mock;unix:abstract=mock", null)]
    [InlineData("disabled:", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("tcp:host=mock.invalid,port=1", "disabled:")]
    [InlineData("nonce-tcp:host=mock.invalid;unix:path=/run/mock", "unix:path=/run/mock")]
    [InlineData("unix:path=/run/mock;tcp:host=mock.invalid", "unix:path=/run/mock")]
    [InlineData("unixexec:path=ssh,argv1=mock.invalid", "disabled:")]
    public void A_bus_on_another_computer_is_taken_out_of_the_environment(
        string? value,
        string? expected
    )
    {
        foreach (
            var name in new[]
            {
                "DBUS_SESSION_BUS_ADDRESS",
                "DBUS_SYSTEM_BUS_ADDRESS",
                "AT_SPI_BUS_ADDRESS",
            }
        )
        {
            var written = new List<(string, string)>();

            var changed = LocalBus.Refuse(
                each => each == name ? value : null,
                (each, to) => written.Add((each, to))
            );

            Assert.Equal(expected is null ? [] : [(name, expected)], written);
            Assert.Equal(expected is null ? [] : [name], changed);
        }
    }

    [Fact]
    public async Task The_clock_goes_on_and_rings_timers()
    {
        var clock = OsTraits.Current.Clock;
        var start = clock.GetTimestamp();

        await Task.Delay(TimeSpan.FromMilliseconds(50), clock, Cancel);

        Assert.InRange(clock.GetElapsedTime(start).TotalMilliseconds, 45, 30_000);
    }

    /// <summary>The kernel counts this time with what the computer has slept.</summary>
    [Fact]
    public async Task On_Linux_it_counts_the_sleep()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has this file");
        var text = await File.ReadAllTextAsync("/proc/uptime", Cancel);

        var clock = OsTraits.Current.Clock;

        var measured = (double)clock.GetTimestamp() / clock.TimestampFrequency;
        Assert.IsType<SleepClock>(clock);
        Assert.InRange(
            measured - double.Parse(text.Split(' ')[0], CultureInfo.InvariantCulture),
            -0.1,
            30
        );
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
}
