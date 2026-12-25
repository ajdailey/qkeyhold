using System.Net;
using System.Net.Mail;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security;
using System.Text.RegularExpressions;
using Mono.Cecil;

namespace QKeyhold.Launcher.Tests;

/// <summary>
/// The rules in <c>docs/architecture-rules.md</c> on types nothing may use. They read the types each
/// compiled module names, wherever the module names them. They are also run on
/// <see cref="TypeSamples"/>, which breaks them.
/// </summary>
public sealed class TypeRules
{
    private const string _network = @"^System\.Net(\.|$)";

    private const string _secureString =
        @"^System\.(Security\.SecureString|Net\.NetworkCredential)$";

    [Fact]
    public void No_shipped_module_uses_the_network() =>
        Assert.Empty(Shipped.All.SelectMany(each => Types(each, _network)));

    /// <summary>
    /// A <see cref="SecureString"/> is not encrypted on Linux and macOS, and every use of its text makes
    /// a copy that somebody has to clear.
    /// </summary>
    [Fact]
    public void No_shipped_module_uses_a_secure_string() =>
        Assert.Empty(Shipped.All.SelectMany(each => Types(each, _secureString)));

    [Fact]
    public void The_rule_on_secure_strings_finds_the_sample() =>
        Assert.Contains(Types(typeof(TypeSamples).Assembly, _secureString), found =>
            found.EndsWith(" uses System.Security.SecureString", StringComparison.Ordinal)
        );

    /// <summary>Each sample names a type that no other code here names.</summary>
    [Theory]
    [InlineData("System.Net.Cookie")]
    [InlineData("System.Net.Dns")]
    [InlineData("System.Net.Mail.SmtpClient")]
    [InlineData("System.Net.NetworkInformation.Ping")]
    [InlineData("System.Net.Sockets.TcpClient")]
    [InlineData("System.Net.Sockets.UdpClient")]
    public void The_rule_finds_each_sample(string type) =>
        Assert.Contains(Types(typeof(TypeSamples).Assembly, _network), found =>
            found.EndsWith(" uses " + type, StringComparison.Ordinal)
        );

    private static List<string> Types(Assembly assembly, string forbidden)
    {
        using var module = ModuleDefinition.ReadModule(assembly.Location);
        return
        [
            .. module
                .GetTypeReferences()
                .Select(type => type.FullName)
                .Where(name => Regex.IsMatch(name, forbidden))
                .Select(name => $"{module.Name} uses {name}"),
        ];
    }

    /// <summary>Code that breaks the rules and never runs.</summary>
    private static class TypeSamples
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

        internal static async Task SecureStringInAsync()
        {
            await Task.Yield();
            using var text = new SecureString();
        }

        internal static Func<Task> InAsyncLambda() =>
            async () =>
            {
                await Task.Yield();
                using var client = new UdpClient();
            };
    }
}
