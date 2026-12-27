using Darkraise.DependencyInjection;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;

namespace Darkraise.Tests.Remote.Guards;

// RG8: a namespace that parses bytes from a peer holds no type until it has a fuzz target and that target's asset.
public sealed class RemoteFuzzGuardTests
{
    [Fact]
    public void Missing_ReportsANamespaceWithoutItsTargetOrAsset()
    {
        string[] namespaces =
        [
            "Darkraise.Remote",
            "Darkraise.Remote.Cryptography",
            "Darkraise.Remote.Ssh.Transport",
            "Darkraise.Remote.Ssh.Authentication.Methods",
            "Darkraise.Remote.Ssh.Forwarding",
            "Darkraise.Remote.Sftp",
        ];
        string[] targets = ["remote-ssh-transport-packets", "remote-ssh-channels-open", "remote-sftp-messages", "png-decode"];
        string[] assets = ["fuzz.remote-ssh-transport-packets", "fuzz.remote-ssh-channels-open", "fuzz.png-decode"];

        Assert.Equal(
            [
                "Darkraise.Remote.Sftp: target remote-sftp-messages has no asset fuzz.remote-sftp-messages",
                "Darkraise.Remote.Ssh.Authentication: no fuzz target whose id starts with remote-ssh-authentication-",
                "Darkraise.Remote.Ssh.Forwarding: no fuzz target whose id starts with remote-ssh-forwarding-",
            ],
            RemoteFuzzRule.Missing(namespaces, targets, assets)
        );
        Assert.Empty(
            RemoteFuzzRule.Missing(
                namespaces,
                [.. targets, "remote-ssh-authentication-userauth", "remote-ssh-forwarding-socks"],
                [
                    .. assets,
                    "fuzz.remote-sftp-messages",
                    "fuzz.remote-ssh-authentication-userauth",
                    "fuzz.remote-ssh-forwarding-socks",
                ]
            )
        );
    }

    [Fact]
    public void Unclassified_ReportsARemoteNamespaceOnNeitherList()
    {
        string[] namespaces =
        [
            "Darkraise.Remote",
            "Darkraise.Remote.Cryptography",
            "Darkraise.Remote.Cryptography.Curves",
            "Darkraise.Remote.Ssh",
            "Darkraise.Remote.Ssh.Transport.Kex",
            "Darkraise.Remote.Ssh.Proxy",
            "Darkraise.Remote.Sftp",
            "Darkraise.Remote.Dns",
            "Darkraise.Remote.Sshx",
            "Darkraise.RemoteControl",
            "Darkraise.Logging",
        ];

        Assert.Equal(
            ["Darkraise.Remote.Dns", "Darkraise.Remote.Ssh.Proxy", "Darkraise.Remote.Sshx"],
            RemoteFuzzRule.Unclassified(namespaces)
        );
    }

    [Fact]
    public void EveryRemoteNamespace_IsClassified()
    {
        IReadOnlyList<string> unclassified = RemoteFuzzRule.Unclassified(CoreNamespaces());

        Assert.True(unclassified.Count == 0, string.Join("\n", unclassified));
        Assert.Contains("Darkraise.Remote", CoreNamespaces());
    }

    private static IEnumerable<string> CoreNamespaces() =>
        typeof(ServiceContainer).Assembly.GetTypes().Select(type => type.Namespace).OfType<string>().Distinct();

    [Fact]
    public void EveryParsingNamespace_HasAFuzzTarget()
    {
        IEnumerable<string> namespaces = CoreNamespaces();
        IEnumerable<string> targets = FuzzTargets.All.Select(target => target.Id);
        IEnumerable<string> assets = VerificationAssets.Locate().Register.Assets.Select(asset => asset.Id);

        IReadOnlyList<string> missing = RemoteFuzzRule.Missing(namespaces, targets, assets);

        Assert.True(missing.Count == 0, string.Join("\n", missing));
        Assert.Equal(
            [
                "Connections",
                "Ssh.Transport",
                "Ssh.Keys",
                "Ssh.KnownHosts",
                "Ssh.Agent",
                "Ssh.Authentication",
                "Ssh.Channels",
                "Ssh.Forwarding",
                "Ssh.Configuration",
                "Sftp",
                "Telnet",
            ],
            RemoteFuzzRule.ParsingNamespaces
        );
    }
}
