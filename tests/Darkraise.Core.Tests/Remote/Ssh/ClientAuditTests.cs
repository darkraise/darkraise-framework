using System.Globalization;
using System.Text.Json;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Ssh;

// The module's half of the client audit. `tools/remote/audit.py client` has ssh-audit and Terrapin-Scanner read what
// Client_offers_modern offers, and compares it with tools/remote/modern.json.
public sealed class ClientAuditTests
{
    private const string PortVariable = "DARKRAISE_REMOTE_AUDIT_PORT";

    // The audit is worth as much as the file that it compares with. The ciphers stand in the order for a processor with AES
    // instructions, which the audit's runner has.
    [Fact]
    public void The_file_of_the_audit_holds_what_the_policy_offers()
    {
        SshAlgorithms modern = SshAlgorithms.Modern with { Ciphers = SshAlgorithms.CiphersFor(hasAesInstructions: true) };
        KexLists offer = KexLists.Offer(modern, [], ChaChaPlace.AsListed);
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.Path("tools/remote/modern.json")));
        Dictionary<string, string[]> lists = document
            .RootElement.EnumerateObject()
            .ToDictionary(
                static list => list.Name,
                static list => list.Value.EnumerateArray().Select(static name => name.GetString()!).ToArray()
            );

        Assert.Equal(5, lists.Count);
        Assert.Equal(offer.KeyExchanges, lists["kex"]);
        Assert.Equal(offer.HostKeys, lists["hostKeys"]);
        Assert.Equal(offer.CiphersToServer, lists["ciphers"]);
        Assert.Equal(offer.CiphersToClient, lists["ciphers"]);
        Assert.Equal(offer.MacsToServer, lists["macs"]);
        Assert.Equal(offer.MacsToClient, lists["macs"]);
        Assert.Equal(offer.CompressionToServer, lists["compression"]);
        Assert.Equal(offer.CompressionToClient, lists["compression"]);
    }

    // Behind the port is a program of the audit, which hangs up when it has read the offer, so the connect fails in any case.
    // What the client offered is the audit's to judge; here it only has to have come so far.
    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task Client_offers_modern()
    {
        string? port = Environment.GetEnvironmentVariable(PortVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(port), $"no listener of the client audit announced ({PortVariable})");
        var progress = new RecordingProgress();
        var options = new SshConnectionOptions("127.0.0.1", "audit")
        {
            Port = int.Parse(port!, CultureInfo.InvariantCulture),
            HostKeyVerifier = new StubVerifier(),
            Authentication = [new SshPasswordAuthentication(SshFace.Password)],
            ConnectTimeout = TimeSpan.FromSeconds(20),
            Progress = progress,
        };

        await Assert.ThrowsAnyAsync<RemoteException>(() =>
            SshConnection.ConnectAsync(options, TestContext.Current.CancellationToken)
        );

        Assert.Contains(RemotePhase.KeyExchange, progress.Steps.Select(static step => step.Phase));
    }
}
