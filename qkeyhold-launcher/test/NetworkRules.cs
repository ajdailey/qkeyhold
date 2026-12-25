using System.Net;
using System.Net.Mail;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rule in <c>docs/architecture-rules.md</c> that the program uses nothing of
/// <c>System.Net</c>. It reads the types each compiled module names, wherever the module names them.
/// It is also run on <see cref="NetworkSamples"/>, which breaks it.
/// </summary>
public sealed class NetworkRules
{
    [Fact]
    public void No_shipped_module_uses_the_network() =>
        Assert.Empty(Shipped.All.SelectMany(NetworkTypes));

    /// <summary>Each sample names a type that no other code here names.</summary>
    [Theory]
    [InlineData("System.Net.Cookie")]
    [InlineData("System.Net.Dns")]
    [InlineData("System.Net.Mail.SmtpClient")]
    [InlineData("System.Net.NetworkInformation.Ping")]
    [InlineData("System.Net.Sockets.TcpClient")]
    [InlineData("System.Net.Sockets.UdpClient")]
    public void The_rule_finds_each_sample(string type) =>
        Assert.Contains(NetworkTypes(typeof(NetworkSamples).Assembly), found =>
            found.EndsWith(" uses " + type, StringComparison.Ordinal)
        );

    private static List<string> NetworkTypes(Assembly assembly)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. module
                .GetTypeReferences()
                .Select(type => type.FullName)
                .Where(name => Regex.IsMatch(name, @"^System\.Net(\.|$)"))
                .Select(name => $"{module.Name} uses {name}"),
        ];
    }

    /// <summary>Code that breaks the rule and never runs.</summary>
    private static class NetworkSamples
    {
        internal static Cookie? Property { get; set; }

        internal static Type TypeOnly() => typeof(SmtpClient);

        internal static string Call() => Dns.GetHostName();

        internal static void Parameter(Ping? ping) => _ = ping;

        internal static async Task InAsync()
        {
            await Task.Yield();
            using var client = new TcpClient();
        }

        internal static Func<Task> InAsyncLambda() =>
            async () =>
            {
                await Task.Yield();
                using var client = new UdpClient();
            };
    }
}
