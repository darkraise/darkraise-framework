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
    public void EveryParsingNamespace_HasAFuzzTarget()
    {
        IEnumerable<string> namespaces = typeof(ServiceContainer)
            .Assembly.GetTypes()
            .Select(type => type.Namespace)
            .OfType<string>()
            .Distinct();
        IEnumerable<string> targets = FuzzTargets.All.Select(target => target.Id);
        IEnumerable<string> assets = VerificationAssets.Locate().Register.Assets.Select(asset => asset.Id);

        IReadOnlyList<string> missing = RemoteFuzzRule.Missing(namespaces, targets, assets);

        Assert.True(missing.Count == 0, string.Join("\n", missing));
        Assert.Equal(11, RemoteFuzzRule.ParsingNamespaces.Length);
        Assert.Contains("Ssh.Authentication", RemoteFuzzRule.ParsingNamespaces);
        Assert.Contains("Ssh.Forwarding", RemoteFuzzRule.ParsingNamespaces);
    }
}
